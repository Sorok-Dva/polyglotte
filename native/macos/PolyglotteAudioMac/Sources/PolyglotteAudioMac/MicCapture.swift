import AudioToolbox
import CoreAudio
import Foundation
import PolyglotteAudioCore

/// Microphone capture on an explicit device (AUHAL, input enabled, output disabled).
/// Delivers float32 interleaved at the device's own rate and channel count on the HAL IO thread.
final class MicHandle: GatedHandle, @unchecked Sendable {
    private let callback: PAAudioCallback
    private let context: ClientContext
    private let events: EventSink
    private var unit: AudioUnit?
    private var watcher: DeviceLossWatcher?
    private var bufferList: UnsafeMutableAudioBufferListPointer?
    private var scratch: UnsafeMutablePointer<Float>?
    private var maxFrames: UInt32 = 0
    private(set) var sampleRate: Double = 0
    private(set) var channels: UInt32 = 0

    private init(gates: HandleGates, callback: PAAudioCallback, eventCallback: PAEventCallback?, context: ClientContext) {
        self.callback = callback
        self.context = context
        self.events = EventSink(callback: eventCallback, context: context, gate: gates.event, label: "polyglotte.audio.mic")
        super.init(gates: gates, queue: DispatchQueue(label: "polyglotte.audio.mic"))
    }

    static func open(uid: String?, callback: PAAudioCallback, eventCallback: PAEventCallback?, context: ClientContext) throws(OpenFailure) -> MicHandle {
        guard let gates = HandleGates.make() else { throw OpenFailure(code: .internalError, message: "Out of memory.") }
        guard let device = HAL.resolveDevice(uid: uid, input: true) else {
            throw OpenFailure(code: .deviceNotFound, message: "Input device not found: \(uid ?? "(default)").")
        }
        guard HAL.channelCount(device, input: true) > 0 else {
            throw OpenFailure(code: .deviceNotFound, message: "The device has no input channels: \(uid ?? "(default)").")
        }
        if Permissions.microphone() == .denied {
            throw OpenFailure(code: .permissionDenied, message: "Microphone access is denied (System Settings → Privacy & Security → Microphone).")
        }
        let handle = MicHandle(gates: gates, callback: callback, eventCallback: eventCallback, context: context)
        do throws(OpenFailure) {
            try handle.start(device: device)
        } catch {
            _ = handle.close()
            throw error
        }
        return handle
    }

    private func start(device: AudioObjectID) throws(OpenFailure) {
        let unit = try AUHAL.make()
        self.unit = unit
        try AUHAL.set(unit, kAudioOutputUnitProperty_EnableIO, kAudioUnitScope_Input, 1, UInt32(1), "EnableIO input")
        try AUHAL.set(unit, kAudioOutputUnitProperty_EnableIO, kAudioUnitScope_Output, 0, UInt32(0), "EnableIO output")
        try AUHAL.set(unit, kAudioOutputUnitProperty_CurrentDevice, kAudioUnitScope_Global, 0, device, "CurrentDevice")

        // Hardware side of the input element: the device's format. AUHAL cannot resample on input,
        // so the client format keeps the device rate and channel count (the .NET side converts).
        guard let hardware = AUHAL.get(unit, kAudioUnitProperty_StreamFormat, kAudioUnitScope_Input, 1, initial: AudioStreamBasicDescription()),
              hardware.mChannelsPerFrame > 0 else {
            throw OpenFailure(code: .unsupportedFormat, message: "Cannot read the input device format.")
        }
        var rate = hardware.mSampleRate
        if !(rate.isFinite && rate > 0) { rate = HAL.nominalSampleRate(device) ?? 0 }
        guard rate.isFinite, rate > 0 else {
            throw OpenFailure(code: .unsupportedFormat, message: "The input device reports no valid sample rate.")
        }
        let channelCount = hardware.mChannelsPerFrame
        try AUHAL.set(unit, kAudioUnitProperty_StreamFormat, kAudioUnitScope_Output, 1, HAL.floatFormat(sampleRate: rate, channels: channelCount), "StreamFormat client")

        let deviceFrames = HAL.get(device, HAL.address(kAudioDevicePropertyBufferFrameSize), initial: UInt32(0)) ?? 0
        let frames = min(max(UInt32(8192), deviceFrames), UInt32(65_536))
        try AUHAL.set(unit, kAudioUnitProperty_MaximumFramesPerSlice, kAudioUnitScope_Global, 0, frames, "MaximumFramesPerSlice")
        maxFrames = frames
        sampleRate = rate
        channels = channelCount
        let floats = Int(frames) * Int(channelCount)
        let buffer = UnsafeMutablePointer<Float>.allocate(capacity: floats)
        buffer.initialize(repeating: 0, count: floats)
        scratch = buffer
        let list = AudioBufferList.allocate(maximumBuffers: 1)
        list[0] = AudioBuffer(mNumberChannels: channelCount, mDataByteSize: UInt32(floats * 4), mData: UnsafeMutableRawPointer(buffer))
        bufferList = list

        let callbackStruct = AURenderCallbackStruct(
            inputProc: { refCon, flags, timeStamp, bus, frameCount, _ in
                Unmanaged<MicHandle>.fromOpaque(refCon).takeUnretainedValue().onInput(flags, timeStamp, bus, frameCount)
            },
            inputProcRefCon: Unmanaged.passUnretained(self).toOpaque()
        )
        try AUHAL.set(unit, kAudioOutputUnitProperty_SetInputCallback, kAudioUnitScope_Global, 0, callbackStruct, "SetInputCallback")
        try AUHAL.check(AudioUnitInitialize(unit), "AudioUnitInitialize")

        let events = self.events
        let watcher = DeviceLossWatcher(device: device, queue: queue, expectedRate: rate) { reason in
            events.post(.deviceLost, reason)
        }
        watcher.start()
        self.watcher = watcher
        try AUHAL.check(AudioOutputUnitStart(unit), "AudioOutputUnitStart")
    }

    /// HAL IO thread.
    private func onInput(
        _ flags: UnsafeMutablePointer<AudioUnitRenderActionFlags>, _ timeStamp: UnsafePointer<AudioTimeStamp>,
        _ bus: UInt32, _ frameCount: UInt32
    ) -> OSStatus {
        guard audioGate.enter() else { return noErr }
        defer { audioGate.leave() }
        guard let unit, let list = bufferList, let scratch, frameCount > 0, frameCount <= maxFrames else { return noErr }
        list[0] = AudioBuffer(mNumberChannels: channels, mDataByteSize: frameCount * channels * 4, mData: UnsafeMutableRawPointer(scratch))
        let status = AudioUnitRender(unit, flags, timeStamp, bus, frameCount, list.unsafeMutablePointer)
        guard status == noErr else { return status }
        callback(context.raw, scratch, Int32(frameCount), Int32(channels), sampleRate)
        return noErr
    }

    override func teardown() {
        watcher?.stop()
        if let unit { AudioOutputUnitStop(unit) }
        audioGate.waitIdleForever() // the unit is stopped: no AudioUnitRender in flight past this point
        AUHAL.dispose(unit)
        unit = nil
        if let list = bufferList { free(list.unsafeMutablePointer) }
        bufferList = nil
        scratch?.deallocate()
        scratch = nil
    }
}
