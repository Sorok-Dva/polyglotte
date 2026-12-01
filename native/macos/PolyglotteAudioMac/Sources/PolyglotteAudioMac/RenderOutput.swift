import AudioToolbox
import CoreAudio
import Foundation
import PolyglotteAudioCore

/// Render to an explicit output device (AUHAL bound by UID). The client format is float32
/// interleaved at the caller's rate/channels; AUHAL converts to the device format (rate included).
final class OutHandle: GatedHandle, @unchecked Sendable {
    private let pull: PAPullCallback
    private let context: ClientContext
    private let events: EventSink
    private var unit: AudioUnit?
    private var watcher: DeviceLossWatcher?
    private let channels: UInt32

    private init(gates: HandleGates, channels: UInt32, pull: PAPullCallback, eventCallback: PAEventCallback?, context: ClientContext) {
        self.pull = pull
        self.context = context
        self.channels = channels
        self.events = EventSink(callback: eventCallback, context: context, gate: gates.event, label: "polyglotte.audio.out")
        super.init(gates: gates, queue: DispatchQueue(label: "polyglotte.audio.out"))
    }

    static func open(
        uid: String?, sampleRate: Double, channels: Int32, pull: PAPullCallback,
        eventCallback: PAEventCallback?, context: ClientContext
    ) throws(OpenFailure) -> OutHandle {
        guard sampleRate.isFinite, sampleRate >= 8000, sampleRate <= 384_000, channels >= 1, channels <= 32 else {
            throw OpenFailure(code: .invalidArgument, message: "Invalid output format: \(sampleRate) Hz, \(channels) channel(s).")
        }
        guard let gates = HandleGates.make() else { throw OpenFailure(code: .internalError, message: "Out of memory.") }
        guard let device = HAL.resolveDevice(uid: uid, input: false) else {
            throw OpenFailure(code: .deviceNotFound, message: "Output device not found: \(uid ?? "(default)").")
        }
        let deviceChannels = HAL.channelCount(device, input: false)
        guard deviceChannels > 0 else {
            throw OpenFailure(code: .deviceNotFound, message: "The device has no output channels: \(uid ?? "(default)").")
        }
        let handle = OutHandle(gates: gates, channels: UInt32(channels), pull: pull, eventCallback: eventCallback, context: context)
        do throws(OpenFailure) {
            try handle.start(device: device, sampleRate: sampleRate, deviceChannels: deviceChannels)
        } catch {
            _ = handle.close()
            throw error
        }
        return handle
    }

    /// Device channel → client channel. Mono feeds every device channel; otherwise 1:1, extra device channels silent.
    static func channelMap(clientChannels: Int, deviceChannels: Int) -> [Int32] {
        (0..<max(0, deviceChannels)).map { index in
            if clientChannels == 1 { return 0 }
            return index < clientChannels ? Int32(index) : -1
        }
    }

    private func start(device: AudioObjectID, sampleRate: Double, deviceChannels: Int) throws(OpenFailure) {
        let unit = try AUHAL.make()
        self.unit = unit
        try AUHAL.set(unit, kAudioOutputUnitProperty_EnableIO, kAudioUnitScope_Output, 0, UInt32(1), "EnableIO output")
        try AUHAL.set(unit, kAudioOutputUnitProperty_EnableIO, kAudioUnitScope_Input, 1, UInt32(0), "EnableIO input")
        try AUHAL.set(unit, kAudioOutputUnitProperty_CurrentDevice, kAudioUnitScope_Global, 0, device, "CurrentDevice")
        try AUHAL.set(unit, kAudioUnitProperty_StreamFormat, kAudioUnitScope_Input, 0, HAL.floatFormat(sampleRate: sampleRate, channels: channels), "StreamFormat client")

        if Int(channels) < deviceChannels {
            // Without a map, mono would only reach the left channel. Best effort: a failure is not fatal.
            var map = Self.channelMap(clientChannels: Int(channels), deviceChannels: deviceChannels)
            _ = map.withUnsafeMutableBytes { raw -> OSStatus in
                guard let base = raw.baseAddress else { return kAudio_ParamError }
                return AudioUnitSetProperty(unit, kAudioOutputUnitProperty_ChannelMap, kAudioUnitScope_Input, 0, base, UInt32(raw.count))
            }
        }

        let callbackStruct = AURenderCallbackStruct(
            inputProc: { refCon, flags, _, _, frameCount, ioData in
                Unmanaged<OutHandle>.fromOpaque(refCon).takeUnretainedValue().onRender(flags, frameCount, ioData)
            },
            inputProcRefCon: Unmanaged.passUnretained(self).toOpaque()
        )
        try AUHAL.set(unit, kAudioUnitProperty_SetRenderCallback, kAudioUnitScope_Input, 0, callbackStruct, "SetRenderCallback")
        try AUHAL.check(AudioUnitInitialize(unit), "AudioUnitInitialize")

        let events = self.events
        let watcher = DeviceLossWatcher(device: device, queue: queue, expectedRate: nil) { reason in
            events.post(.deviceLost, reason)
        }
        watcher.start()
        self.watcher = watcher
        try AUHAL.check(AudioOutputUnitStart(unit), "AudioOutputUnitStart")
    }

    /// HAL IO thread. The buffer is zeroed before the pull, so a short fill plays silence.
    private func onRender(_ flags: UnsafeMutablePointer<AudioUnitRenderActionFlags>, _ frameCount: UInt32, _ ioData: UnsafeMutablePointer<AudioBufferList>?) -> OSStatus {
        guard let ioData else { return noErr }
        let list = UnsafeMutableAudioBufferListPointer(ioData)
        for buffer in list {
            if let data = buffer.mData { memset(data, 0, Int(buffer.mDataByteSize)) }
        }
        guard audioGate.enter() else {
            flags.pointee.insert(.unitRenderAction_OutputIsSilence)
            return noErr
        }
        defer { audioGate.leave() }
        guard list.count == 1, let data = list[0].mData, frameCount > 0,
              Int(list[0].mDataByteSize) >= Int(frameCount) * Int(channels) * 4 else { return noErr }
        pull(context.raw, data.assumingMemoryBound(to: Float.self), Int32(frameCount), Int32(channels))
        return noErr
    }

    override func teardown() {
        watcher?.stop()
        if let unit { AudioOutputUnitStop(unit) }
        audioGate.waitIdleForever() // the unit is stopped: whatever is in flight is finishing
        AUHAL.dispose(unit)
        unit = nil
    }
}
