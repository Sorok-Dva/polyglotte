import CoreAudio
import Foundation
import PolyglotteAudioCore

/// The one C trampoline of every HALListener. A single stored function pointer, so add and remove
/// always pass the same (proc, refcon) pair, which is how Core Audio matches listeners.
/// (The block-based API was measured not to remove listeners from Swift: see ListenerSelfTest.)
nonisolated(unsafe) private let halListenerTrampoline: AudioObjectPropertyListenerProc = { _, _, _, clientData in
    guard let clientData else { return noErr }
    let box = Unmanaged<HALListener.Box>.fromOpaque(clientData).takeUnretainedValue()
    guard box.gate.enter() else { return noErr }
    defer { box.gate.leave() }
    box.queue.async(execute: box.handler) // never blocks the HAL notification thread
    return noErr
}

private struct OpaqueBox: @unchecked Sendable {
    let raw: UnsafeMutableRawPointer
}

/// One Core Audio property listener (function-pointer API). The handler runs on `queue`.
final class HALListener: @unchecked Sendable {
    final class Box: @unchecked Sendable {
        let gate: CallbackGate
        let queue: DispatchQueue
        let handler: @Sendable () -> Void

        init(gate: CallbackGate, queue: DispatchQueue, handler: @escaping @Sendable () -> Void) {
            self.gate = gate
            self.queue = queue
            self.handler = handler
        }
    }

    let object: AudioObjectID
    let address: AudioObjectPropertyAddress
    private let queue: DispatchQueue
    private let handler: @Sendable () -> Void
    private let lock = NSLock()
    private var registered: (box: Box, refcon: UnsafeMutableRawPointer)?

    init(object: AudioObjectID, address: AudioObjectPropertyAddress, queue: DispatchQueue, handler: @escaping @Sendable () -> Void) {
        self.object = object
        self.address = address
        self.queue = queue
        self.handler = handler
    }

    @discardableResult
    func add() -> OSStatus {
        lock.lock()
        defer { lock.unlock() }
        if registered != nil { return noErr }
        guard let gate = CallbackGate() else { return kAudioHardwareUnspecifiedError }
        let box = Box(gate: gate, queue: queue, handler: handler)
        let refcon = Unmanaged.passRetained(box).toOpaque()
        var addr = address
        let status = AudioObjectAddPropertyListener(object, &addr, halListenerTrampoline, refcon)
        if status == noErr {
            registered = (box, refcon)
        } else {
            Unmanaged<Box>.fromOpaque(refcon).release()
        }
        return status
    }

    /// After return the handler is never scheduled again (a run already queued may still happen).
    @discardableResult
    func remove() -> OSStatus {
        lock.lock()
        defer { lock.unlock() }
        guard let current = registered else { return noErr }
        var addr = address
        let status = AudioObjectRemovePropertyListener(object, &addr, halListenerTrampoline, current.refcon)
        registered = nil
        current.box.gate.close()
        current.box.gate.waitIdleForever() // the trampoline never blocks
        // A notification thread that read the refcon just before removal may not have entered the
        // gate yet: release the box later instead of now.
        let opaque = OpaqueBox(raw: current.refcon)
        DispatchQueue.global(qos: .utility).asyncAfter(deadline: .now() + .seconds(5)) {
            Unmanaged<Box>.fromOpaque(opaque.raw).release()
        }
        return status
    }

    /// Self-test control: removal with the right proc but another refcon must not remove anything.
    func removeWithWrongRefcon() -> OSStatus {
        var addr = address
        var other: UInt8 = 0
        return withUnsafeMutablePointer(to: &other) {
            AudioObjectRemovePropertyListener(object, &addr, halListenerTrampoline, UnsafeMutableRawPointer($0))
        }
    }
}

/// Watches one device for disappearance (IsAlive, device list) and, optionally, for a nominal
/// sample-rate change. Reports at most once, on `queue`.
final class DeviceLossWatcher: @unchecked Sendable {
    private let device: AudioObjectID
    private let queue: DispatchQueue
    private let expectedRate: Double?
    private let onLost: @Sendable (String) -> Void
    private var reported = false // queue-confined
    private var listeners: [HALListener] = []

    init(device: AudioObjectID, queue: DispatchQueue, expectedRate: Double?, onLost: @escaping @Sendable (String) -> Void) {
        self.device = device
        self.queue = queue
        self.expectedRate = expectedRate
        self.onLost = onLost
    }

    func start() {
        var addresses = [(device, HAL.address(kAudioDevicePropertyDeviceIsAlive)), (HAL.system, HAL.address(kAudioHardwarePropertyDevices))]
        if expectedRate != nil { addresses.append((device, HAL.address(kAudioDevicePropertyNominalSampleRate))) }
        for (object, address) in addresses {
            let listener = HALListener(object: object, address: address, queue: queue) { [weak self] in self?.check() }
            if listener.add() == noErr { listeners.append(listener) }
        }
    }

    /// Not to be called on `queue`.
    func stop() {
        for listener in listeners { listener.remove() }
        listeners.removeAll()
    }

    private func check() {
        if reported { return }
        var reason: String?
        if !HAL.deviceIDs().contains(device) || !HAL.isAlive(device) {
            reason = "The audio device is no longer available."
        } else if let expectedRate, let rate = HAL.nominalSampleRate(device) {
            if !(rate.isFinite && rate > 0) {
                reason = "The audio device reports an invalid sample rate; reopen it."
            } else if abs(rate - expectedRate) > 0.5 {
                reason = "The audio device sample rate changed (\(Self.hertz(expectedRate)) → \(Self.hertz(rate)) Hz); reopen it."
            }
        }
        guard let reason else { return }
        reported = true
        onLost(reason)
    }

    /// Never traps: non-finite or out-of-range values print as "?".
    static func hertz(_ value: Double) -> String {
        guard value.isFinite, value > 0, value < 10_000_000 else { return "?" }
        return String(Int(value.rounded()))
    }
}

/// Global device-list / default-device notifications for `pa_set_devices_changed_callback`.
final class DeviceChangeMonitor: @unchecked Sendable {
    static let shared = DeviceChangeMonitor()

    private final class Registration: @unchecked Sendable {
        let callback: PANotifyCallback
        let context: ClientContext
        let gate: CallbackGate

        init(callback: PANotifyCallback, context: ClientContext, gate: CallbackGate) {
            self.callback = callback
            self.context = context
            self.gate = gate
        }
    }

    private let queue = DispatchQueue(label: "polyglotte.audio.devices")
    private let lock = NSLock()
    private var current: Registration?
    private var installed = false
    private var listeners: [HALListener] = []
    private var pending = false // queue-confined

    /// PA_OK, PA_CLOSE_DEFERRED (replaced from inside the callback) or PA_ERR_CLOSE_TIMEOUT
    /// (the previous callback is still running: its registration is leaked, its ctx must stay valid).
    func set(callback: PANotifyCallback?, context: ClientContext) -> Int32 {
        var newRegistration: Registration?
        if let callback {
            guard let gate = CallbackGate() else { return PAError.internalError.rawValue }
            newRegistration = Registration(callback: callback, context: context, gate: gate)
        }
        lock.lock()
        let old = current
        current = newRegistration
        let mustInstall = !installed && newRegistration != nil
        if mustInstall { installed = true }
        lock.unlock()
        if mustInstall { install() }

        guard let old else { return PAError.ok.rawValue }
        old.gate.close()
        if old.gate.currentThreadInside { return PACloseResult.deferred }
        if !old.gate.waitIdle(timeoutMs: CallbackGate.clientCallbackTimeoutMs) {
            Leaks.keep(old)
            LastError.set("pa_set_devices_changed_callback: the previous callback did not return within \(CallbackGate.clientCallbackTimeoutMs) ms; its ctx must stay valid forever.")
            return PAError.closeTimeout.rawValue
        }
        return PAError.ok.rawValue
    }

    private func install() {
        // Installed once for the lifetime of the process; harmless when no callback is set.
        for selector in [kAudioHardwarePropertyDevices, kAudioHardwarePropertyDefaultInputDevice, kAudioHardwarePropertyDefaultOutputDevice] {
            let listener = HALListener(object: HAL.system, address: HAL.address(selector), queue: queue) { [weak self] in self?.schedule() }
            if listener.add() == noErr { listeners.append(listener) }
        }
    }

    private func schedule() {
        if pending { return }
        pending = true
        // Coalesces bursts (plugging a USB headset fires several notifications).
        queue.asyncAfter(deadline: .now() + .milliseconds(150)) { [weak self] in
            guard let self else { return }
            pending = false
            fire()
        }
    }

    private func fire() {
        lock.lock()
        let registration = current
        lock.unlock()
        guard let registration, registration.gate.enter() else { return }
        defer { registration.gate.leave() }
        registration.callback(registration.context.raw)
    }
}

/// `pa-probe --listener-selftest`.
/// 1. Adds and removes a listener on kAudioHardwarePropertyDevices N times.
/// 2. Functional check: Core Audio may return noErr for a listener it does not know, so the status
///    alone proves nothing. A listener on kAudioHardwarePropertyProcessIsAudible (a flag of the
///    calling process only; the probe plays nothing) is notified while the flag is toggled:
///    it must fire while registered, keep firing after a "removal" with a freshly bridged block
///    (control), and stop firing after the removal with the stored block.
/// Touches no microphone, tap or output; the flag is restored at the end.
public enum ListenerSelfTest {
    public struct Report: Codable, Sendable {
        public var iterations: Int
        public var addFailures: [Int32]
        public var removeFailures: [Int32]
        public var wrongRefconRemoveStatus: Int32
        public var removeStatus: Int32
        /// Notifications seen while registered (> 0 means the functional check is meaningful).
        public var firedWhileRegistered: Int
        /// Notifications after a removal with a wrong refcon (> 0: Core Audio matches precisely).
        public var firedAfterWrongRefconRemove: Int
        /// Notifications after the real removal (must be 0).
        public var firedAfterRemove: Int
        public var functionalCheckRan: Bool
        public var passed: Bool
    }

    private final class Counter: @unchecked Sendable {
        private let lock = NSLock()
        private var value = 0
        func increment() { lock.lock(); value += 1; lock.unlock() }
        func take() -> Int { lock.lock(); defer { value = 0; lock.unlock() }; return value }
    }

    public static func run(iterations: Int) -> Report {
        let count = max(1, iterations)
        let queue = DispatchQueue(label: "polyglotte.audio.listener-selftest")
        var addFailures: [Int32] = []
        var removeFailures: [Int32] = []
        for _ in 0..<count {
            let listener = HALListener(object: HAL.system, address: HAL.address(kAudioHardwarePropertyDevices), queue: queue) {}
            let added = listener.add()
            if added != noErr { addFailures.append(added) }
            let removed = listener.remove()
            if removed != noErr { removeFailures.append(removed) }
        }

        let address = HAL.address(kAudioHardwarePropertyProcessIsAudible)
        let original = HAL.get(HAL.system, address, initial: UInt32(1)) ?? 1
        let counter = Counter()
        let listener = HALListener(object: HAL.system, address: address, queue: queue) { counter.increment() }
        func toggle() -> Bool {
            let ok = setAudible(original == 0 ? 1 : 0) && setAudible(original)
            usleep(200_000)
            queue.sync {} // drain notifications already queued
            return ok
        }
        let added = listener.add()
        let toggled = added == noErr && toggle()
        let whileRegistered = counter.take()
        let freshStatus = listener.removeWithWrongRefcon()
        _ = toggle()
        let afterFresh = counter.take()
        let storedStatus = listener.remove()
        _ = toggle()
        let afterStored = counter.take()
        _ = setAudible(original)

        let functional = toggled && whileRegistered > 0
        let passed = addFailures.isEmpty && removeFailures.isEmpty && storedStatus == noErr
            && functional && afterStored == 0
        return Report(
            iterations: count,
            addFailures: addFailures,
            removeFailures: removeFailures,
            wrongRefconRemoveStatus: freshStatus,
            removeStatus: storedStatus,
            firedWhileRegistered: whileRegistered,
            firedAfterWrongRefconRemove: afterFresh,
            firedAfterRemove: afterStored,
            functionalCheckRan: functional,
            passed: passed
        )
    }

    private static func setAudible(_ value: UInt32) -> Bool {
        var address = HAL.address(kAudioHardwarePropertyProcessIsAudible)
        var data = value
        return AudioObjectSetPropertyData(HAL.system, &address, 0, nil, UInt32(MemoryLayout<UInt32>.size), &data) == noErr
    }
}
