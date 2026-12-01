import AudioToolbox
import CoreAudio
import CPolyglotteSupport
import Foundation
import PolyglotteAudioCore

/// Audio process objects and what identifies them (bundle ID, enclosing .app, parent chain).
enum AudioProcesses {
    /// Full description of every audio process (diagnostics: `pa_tap_dry_run_json`).
    static func candidates() -> [AudioProcessCandidate] {
        var pathCache: [Int32: [String]] = [:]
        return HAL.processObjects().map { object in
            let pid = pid(of: object)
            return AudioProcessCandidate(
                objectID: object,
                pid: pid,
                bundleID: bundleID(of: object),
                executablePath: executablePath(pid),
                enclosingBundleIDs: bundleIDs(of: pid, cache: &pathCache),
                ancestorBundleIDs: ancestorBundleIDs(of: pid, cache: &pathCache),
                isRunningOutput: HAL.get(object, HAL.address(kAudioProcessPropertyIsRunningOutput), initial: UInt32(0)).map { $0 != 0 }
            )
        }
    }

    /// Cheap verdict for one process object (the tap's poll): the bundle ID decides alone when the
    /// HAL reports one; only processes without one pay for path and parent-chain lookups.
    static func verdict(for object: AudioObjectID, prefix: String) -> ProcessMatchCache.Verdict {
        let pid = pid(of: object)
        if pid == getpid() { return ProcessMatchCache.Verdict(matched: false, cacheable: true) }
        var pathCache: [Int32: [String]] = [:]
        let result = BundlePrefixMatcher.lazyMatch(
            bundleID: bundleID(of: object),
            prefix: prefix,
            enclosingBundleIDs: { bundleIDs(of: pid, cache: &pathCache) },
            ancestorBundleIDs: { ancestorBundleIDs(of: pid, cache: &pathCache) }
        )
        return ProcessMatchCache.Verdict(matched: result.reason != nil, cacheable: result.cacheable)
    }

    static func pid(of object: AudioObjectID) -> Int32 {
        HAL.get(object, HAL.address(kAudioProcessPropertyPID), initial: pid_t(0)) ?? 0
    }

    static func bundleID(of object: AudioObjectID) -> String? {
        HAL.string(object, HAL.address(kAudioProcessPropertyBundleID))
    }

    private static func bundleIDs(of pid: Int32, cache: inout [Int32: [String]]) -> [String] {
        if let cached = cache[pid] { return cached }
        let ids = BundlePrefixMatcher.enclosingAppPaths(executablePath(pid)).compactMap { Bundle(path: $0)?.bundleIdentifier }
        cache[pid] = ids
        return ids
    }

    private static func ancestorBundleIDs(of pid: Int32, cache: inout [Int32: [String]]) -> [String] {
        var ancestors: [String] = []
        var parent = pgl_support_parent_pid(pid)
        var depth = 0
        while parent > 1 && depth < 8 {
            ancestors.append(contentsOf: bundleIDs(of: parent, cache: &cache))
            parent = pgl_support_parent_pid(parent)
            depth += 1
        }
        return ancestors
    }

    static func executablePath(_ pid: Int32) -> String? {
        guard pid > 0 else { return nil }
        var buffer = [CChar](repeating: 0, count: 4096)
        let length = buffer.withUnsafeMutableBufferPointer { raw -> Int32 in
            guard let base = raw.baseAddress else { return -1 }
            return pgl_support_proc_path(pid, base, UInt32(raw.count))
        }
        guard length > 0 else { return nil }
        return String(decoding: buffer.prefix(Int(length)).map { UInt8(bitPattern: $0) }, as: UTF8.self)
    }
}

/// One process tap + private aggregate device + IOProc for a fixed set of process objects.
final class TapSession: @unchecked Sendable {
    private let gate: CallbackGate
    private let handleGate: CallbackGate
    private let callback: PAAudioCallback
    private let context: ClientContext
    private var tapID = AudioObjectID(kAudioObjectUnknown)
    private var aggregateID = AudioObjectID(kAudioObjectUnknown)
    private var procID: AudioDeviceIOProcID?
    private var sampleRate: Double = 48_000
    private var tapChannels = 2
    private let scratchFrames = 16_384
    private let scratchChannels = 8
    private let scratch: UnsafeMutablePointer<Float>
    private var destroyed = false

    private init(gate: CallbackGate, handleGate: CallbackGate, callback: PAAudioCallback, context: ClientContext) {
        self.gate = gate
        self.handleGate = handleGate
        self.callback = callback
        self.context = context
        scratch = UnsafeMutablePointer<Float>.allocate(capacity: scratchFrames * scratchChannels)
        scratch.initialize(repeating: 0, count: scratchFrames * scratchChannels)
    }

    deinit { scratch.deallocate() }

    static func create(
        processObjects: [UInt32], label: String, options: TapOptions, handleGate: CallbackGate, callback: PAAudioCallback,
        context: ClientContext
    ) throws(OpenFailure) -> TapSession {
        guard let gate = CallbackGate() else { throw OpenFailure(code: .internalError, message: "Out of memory.") }
        let session = TapSession(gate: gate, handleGate: handleGate, callback: callback, context: context)
        do throws(OpenFailure) {
            try session.build(processObjects: processObjects, label: label, options: options)
        } catch {
            session.destroy()
            throw error
        }
        return session
    }

    private static func failure(_ what: String, _ status: OSStatus) -> OpenFailure {
        OpenFailure(code: .audioUnit, message: "\(what) failed: \(HAL.describe(status)).", osStatus: status)
    }

    /// Muted only with PA_TAP_OPTION_MUTE; otherwise the user keeps hearing the tapped processes normally.
    static func muteBehavior(for options: TapOptions) -> CATapMuteBehavior {
        options.muted ? .muted : .unmuted
    }

    private func build(processObjects: [UInt32], label: String, options: TapOptions) throws(OpenFailure) {
        let description = CATapDescription(stereoMixdownOfProcesses: processObjects.map { AudioObjectID($0) })
        description.uuid = UUID()
        description.name = "Polyglotte (\(label))"
        description.isPrivate = true
        description.muteBehavior = Self.muteBehavior(for: options)

        var tap = AudioObjectID(kAudioObjectUnknown)
        var status = AudioHardwareCreateProcessTap(description, &tap)
        guard status == noErr, tap != kAudioObjectUnknown else { throw Self.failure("AudioHardwareCreateProcessTap", status) }
        tapID = tap
        if let format = HAL.get(tap, HAL.address(kAudioTapPropertyFormat), initial: AudioStreamBasicDescription()) {
            if format.mSampleRate.isFinite && format.mSampleRate > 0 { sampleRate = format.mSampleRate }
            if format.mChannelsPerFrame > 0 { tapChannels = Int(format.mChannelsPerFrame) }
        }

        var aggregate: [String: Any] = [
            kAudioAggregateDeviceNameKey: "Polyglotte tap",
            kAudioAggregateDeviceUIDKey: DeviceList.privateUIDPrefix + "tap." + UUID().uuidString,
            kAudioAggregateDeviceIsPrivateKey: true,
            kAudioAggregateDeviceIsStackedKey: false,
            kAudioAggregateDeviceTapAutoStartKey: true,
            kAudioAggregateDeviceSubDeviceListKey: [[String: Any]](),
            kAudioAggregateDeviceTapListKey: [
                [kAudioSubTapUIDKey: description.uuid.uuidString, kAudioSubTapDriftCompensationKey: true] as [String: Any],
            ],
        ]
        // Diagnostic switch: clock the aggregate on the system output device (Apple sample layout).
        if ProcessInfo.processInfo.environment["PA_TAP_WITH_OUTPUT_CLOCK"] == "1",
           let output = HAL.get(HAL.system, HAL.address(kAudioHardwarePropertyDefaultSystemOutputDevice), initial: AudioObjectID(0)),
           let outputUID = HAL.uid(output) {
            aggregate[kAudioAggregateDeviceMainSubDeviceKey] = outputUID
            aggregate[kAudioAggregateDeviceSubDeviceListKey] = [[kAudioSubDeviceUIDKey: outputUID] as [String: Any]]
        }
        var device = AudioObjectID(kAudioObjectUnknown)
        status = AudioHardwareCreateAggregateDevice(aggregate as CFDictionary, &device)
        guard status == noErr, device != kAudioObjectUnknown else { throw Self.failure("AudioHardwareCreateAggregateDevice", status) }
        aggregateID = device
        if let rate = HAL.nominalSampleRate(device), rate.isFinite, rate > 0 { sampleRate = rate }

        var proc: AudioDeviceIOProcID?
        status = AudioDeviceCreateIOProcID(device, { _, _, input, _, _, _, clientData in
            guard let clientData else { return noErr }
            Unmanaged<TapSession>.fromOpaque(clientData).takeUnretainedValue().onIO(input)
            return noErr
        }, Unmanaged.passUnretained(self).toOpaque(), &proc)
        guard status == noErr, let proc else { throw Self.failure("AudioDeviceCreateIOProcID", status) }
        procID = proc
        status = AudioDeviceStart(device, proc)
        guard status == noErr else { throw Self.failure("AudioDeviceStart", status) }
    }

    /// HAL IO thread of the aggregate device.
    private func onIO(_ input: UnsafePointer<AudioBufferList>) {
        guard gate.enter() else { return }
        defer { gate.leave() }
        let list = UnsafeMutableAudioBufferListPointer(UnsafeMutablePointer(mutating: input))
        let count = list.count
        guard count > 0 else { return }
        let last = list[count - 1]
        if count == 1 || last.mNumberChannels >= 2 {
            // Interleaved (the usual case). With sub-devices the tap's stream comes last.
            let channels = Int(last.mNumberChannels)
            guard channels > 0, let data = last.mData else { return }
            let frames = Int(last.mDataByteSize) / (4 * channels)
            deliver(data.assumingMemoryBound(to: Float.self), frames, channels)
            return
        }
        // Non-interleaved mono buffers: interleave the trailing ones into the scratch buffer.
        let channels = min(count, max(1, tapChannels), scratchChannels)
        let first = count - channels
        var frames = scratchFrames
        for index in first..<count { frames = min(frames, Int(list[index].mDataByteSize) / 4) }
        guard frames > 0 else { return }
        for channel in 0..<channels {
            guard let source = list[first + channel].mData?.assumingMemoryBound(to: Float.self) else { return }
            for frame in 0..<frames { scratch[frame * channels + channel] = source[frame] }
        }
        deliver(scratch, frames, channels)
    }

    private func deliver(_ samples: UnsafePointer<Float>, _ frames: Int, _ channels: Int) {
        guard frames > 0, handleGate.enter() else { return }
        defer { handleGate.leave() }
        callback(context.raw, samples, Int32(clamping: frames), Int32(clamping: channels), sampleRate)
    }

    /// Stops IO, waits for the IOProc, destroys the IOProc, the aggregate device and the tap. Idempotent.
    func destroy() {
        if destroyed { return }
        destroyed = true
        if let procID, aggregateID != kAudioObjectUnknown { AudioDeviceStop(aggregateID, procID) }
        gate.close()
        gate.waitIdleForever() // AudioDeviceStop returned: an IOProc still in flight is finishing
        if let procID, aggregateID != kAudioObjectUnknown { AudioDeviceDestroyIOProcID(aggregateID, procID) }
        procID = nil
        if aggregateID != kAudioObjectUnknown { AudioHardwareDestroyAggregateDevice(aggregateID) }
        aggregateID = AudioObjectID(kAudioObjectUnknown)
        if tapID != kAudioObjectUnknown { AudioHardwareDestroyProcessTap(tapID) }
        tapID = AudioObjectID(kAudioObjectUnknown)
    }
}

/// Captures every process whose bundle ID starts with a prefix, following processes as they come
/// and go, and following the audio-capture permission while it is not known to be granted.
final class TapHandle: GatedHandle, @unchecked Sendable {
    private static let pollInterval: DispatchTimeInterval = .seconds(3)

    private let prefix: String
    private let options: TapOptions
    private let callback: PAAudioCallback
    private let context: ClientContext
    private let events: EventSink
    private let stateLock = NSLock()
    private var attached = false
    private var listener: HALListener?
    // Queue-confined:
    private let matchCache = ProcessMatchCache()
    private var permission: PAPermission
    private var session: TapSession?
    private var currentIDs: [UInt32] = []
    private var failedIDs: [UInt32] = []
    private var reevaluatePending = false
    private var timer: DispatchSourceTimer?

    private init(
        gates: HandleGates, prefix: String, options: TapOptions, permission: PAPermission, callback: PAAudioCallback,
        eventCallback: PAEventCallback?, context: ClientContext
    ) {
        self.prefix = prefix
        self.options = options
        self.permission = permission
        self.callback = callback
        self.context = context
        self.events = EventSink(callback: eventCallback, context: context, gate: gates.event, label: "polyglotte.audio.tap")
        super.init(gates: gates, queue: DispatchQueue(label: "polyglotte.audio.tap"))
    }

    var isAttached: Bool {
        stateLock.lock()
        defer { stateLock.unlock() }
        return attached
    }

    static func currentOS() -> OSVersion {
        let version = ProcessInfo.processInfo.operatingSystemVersion
        return OSVersion(version.majorVersion, version.minorVersion, version.patchVersion)
    }

    static func open(
        prefix: String, options: TapOptions, callback: PAAudioCallback, eventCallback: PAEventCallback?, context: ClientContext
    ) -> (TapHandle?, PATapStatus, String) {
        let permission = Permissions.audioCapture()
        guard let gates = HandleGates.make() else { return (nil, .error, "Out of memory.") }
        let handle = TapHandle(
            gates: gates, prefix: prefix, options: options, permission: permission, callback: callback,
            eventCallback: eventCallback, context: context
        )
        var preflight = PATapStatus.error
        var createStatus: Int32?
        var failure: OpenFailure?
        handle.queue.sync {
            let ids = handle.matchingIDs()
            preflight = TapStatusMapping.preflight(os: currentOS(), permission: permission, matchingProcesses: ids.count)
            guard preflight == .ok else { return }
            do throws(OpenFailure) {
                try handle.attach(ids)
                createStatus = 0
            } catch {
                createStatus = error.osStatus ?? PAError.audioUnit.rawValue
                failure = error
            }
        }
        let status = TapStatusMapping.afterCreate(
            preflight: preflight,
            createStatus: createStatus,
            isPermissionError: createStatus == kAudioDevicePermissionsError,
            permissionAfterFailure: failure == nil ? permission : Permissions.audioCapture()
        )
        guard status.returnsHandle else {
            _ = handle.close()
            return (nil, status, message(for: status, failure: failure))
        }
        handle.installListener()
        handle.queue.sync { handle.startTimer() }
        return (handle, status, status == .noProcess ? "No running process matches \(prefix); waiting for one." : "")
    }

    private static func message(for status: PATapStatus, failure: OpenFailure?) -> String {
        switch status {
        case .permissionDenied:
            return "Audio capture is denied (System Settings → Privacy & Security → Screen & System Audio Recording)."
                + (failure.map { " \($0.message)" } ?? "")
        case .unsupportedOS:
            return "Core Audio process taps need macOS 14.2 or later."
        default:
            return failure?.message ?? "Process tap failed."
        }
    }

    /// On `queue`.
    private func matchingIDs() -> [UInt32] {
        let prefix = self.prefix
        return matchCache.matchingIDs(objects: HAL.processObjects()) { AudioProcesses.verdict(for: $0, prefix: prefix) }
    }

    private func installListener() {
        let listener = HALListener(object: HAL.system, address: HAL.address(kAudioHardwarePropertyProcessObjectList), queue: queue) { [weak self] in
            self?.scheduleReevaluate()
        }
        if listener.add() == noErr { self.listener = listener }
    }

    /// On `queue`.
    private func startTimer() {
        let timer = DispatchSource.makeTimerSource(queue: queue)
        timer.schedule(deadline: .now() + Self.pollInterval, repeating: Self.pollInterval)
        timer.setEventHandler { [weak self] in self?.reevaluate() }
        timer.resume()
        self.timer = timer
    }

    private func scheduleReevaluate() {
        if reevaluatePending { return }
        reevaluatePending = true
        // Discord starts several helpers in a burst: debounce before rebuilding the tap.
        queue.asyncAfter(deadline: .now() + .milliseconds(300)) { [weak self] in
            guard let self else { return }
            reevaluatePending = false
            reevaluate()
        }
    }

    /// On `queue`.
    private func attach(_ ids: [UInt32]) throws(OpenFailure) {
        let session = try TapSession.create(
            processObjects: ids, label: prefix, options: options, handleGate: audioGate, callback: callback, context: context
        )
        self.session = session
        currentIDs = ids
        failedIDs = []
        setAttached(true)
    }

    /// On `queue`. Returns whether a tap was running.
    @discardableResult
    private func detach() -> Bool {
        let wasAttached = session != nil
        session?.destroy()
        session = nil
        currentIDs = []
        setAttached(false)
        return wasAttached
    }

    private func setAttached(_ value: Bool) {
        stateLock.lock()
        attached = value
        stateLock.unlock()
    }

    /// On `queue`.
    private func reevaluate() {
        if audioGate.isClosed { return }

        if TapStatusMapping.shouldRecheckPermission(permission) {
            let now = Permissions.audioCapture()
            let transition = TapStatusMapping.permissionTransition(from: permission, to: now)
            permission = now
            switch transition {
            case .revoke:
                detach()
                failedIDs = []
                events.post(.permissionDenied, "Audio capture is denied (System Settings → Privacy & Security → Screen & System Audio Recording).")
            case .restore:
                failedIDs = []
            case .none:
                break
            }
        }
        if permission == .denied { return } // detached until granted again

        let ids = matchingIDs()
        if ids == currentIDs && (session != nil || ids.isEmpty) { return }
        if !ids.isEmpty && ids == failedIDs { return } // already failed for this set; wait for a change
        let wasAttached = detach()
        if ids.isEmpty {
            if wasAttached { events.post(.tapDetached, "No running process matches \(prefix) any more.") }
            return
        }
        do throws(OpenFailure) {
            try attach(ids)
            events.post(.tapAttached, "Capturing \(ids.count) process(es) matching \(prefix).")
        } catch {
            failedIDs = ids
            if wasAttached { events.post(.tapDetached, "Process tap lost.") }
            let denied = error.osStatus == kAudioDevicePermissionsError || Permissions.audioCapture() == .denied
            if denied {
                permission = .denied
                events.post(.permissionDenied, "Audio capture is denied. \(error.message)")
            } else {
                events.post(.error, error.message)
            }
        }
    }

    override func teardown() {
        listener?.remove()
        listener = nil
        queue.sync {
            timer?.cancel()
            timer = nil
            detach()
        }
        audioGate.waitIdleForever() // every session was stopped with AudioDeviceStop
    }
}
