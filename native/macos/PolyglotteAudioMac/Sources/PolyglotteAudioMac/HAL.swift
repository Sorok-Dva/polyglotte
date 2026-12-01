import AudioToolbox
import CoreAudio
import Foundation
import PolyglotteAudioCore

/// Small, crash-free wrappers around AudioObjectGetPropertyData.
enum HAL {
    static let system = AudioObjectID(kAudioObjectSystemObject)

    static func address(
        _ selector: AudioObjectPropertySelector,
        _ scope: AudioObjectPropertyScope = kAudioObjectPropertyScopeGlobal,
        _ element: AudioObjectPropertyElement = kAudioObjectPropertyElementMain
    ) -> AudioObjectPropertyAddress {
        AudioObjectPropertyAddress(mSelector: selector, mScope: scope, mElement: element)
    }

    static func get<T>(_ object: AudioObjectID, _ address: AudioObjectPropertyAddress, initial: T) -> T? {
        var addr = address
        var value = initial
        var size = UInt32(MemoryLayout<T>.size)
        let status = withUnsafeMutablePointer(to: &value) { AudioObjectGetPropertyData(object, &addr, 0, nil, &size, $0) }
        return status == noErr ? value : nil
    }

    static func array<T>(_ object: AudioObjectID, _ address: AudioObjectPropertyAddress, initial: T) -> [T] {
        var addr = address
        var size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(object, &addr, 0, nil, &size) == noErr, size > 0 else { return [] }
        let count = Int(size) / MemoryLayout<T>.stride
        guard count > 0 else { return [] }
        var values = [T](repeating: initial, count: count)
        let status = values.withUnsafeMutableBytes { raw -> OSStatus in
            guard let base = raw.baseAddress else { return kAudioHardwareUnspecifiedError }
            return AudioObjectGetPropertyData(object, &addr, 0, nil, &size, base)
        }
        guard status == noErr else { return [] }
        let actual = Int(size) / MemoryLayout<T>.stride
        return Array(values.prefix(actual))
    }

    static func string(_ object: AudioObjectID, _ address: AudioObjectPropertyAddress) -> String? {
        var addr = address
        var ref: Unmanaged<CFString>?
        var size = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
        let status = withUnsafeMutablePointer(to: &ref) { AudioObjectGetPropertyData(object, &addr, 0, nil, &size, $0) }
        guard status == noErr, let ref else { return nil }
        return ref.takeRetainedValue() as String
    }

    static func deviceIDs() -> [AudioObjectID] {
        array(system, address(kAudioHardwarePropertyDevices), initial: AudioObjectID(0))
    }

    static func defaultDevice(input: Bool) -> AudioObjectID? {
        let selector = input ? kAudioHardwarePropertyDefaultInputDevice : kAudioHardwarePropertyDefaultOutputDevice
        guard let id = get(system, address(selector), initial: AudioObjectID(0)), id != kAudioObjectUnknown else { return nil }
        return id
    }

    static func uid(_ device: AudioObjectID) -> String? {
        string(device, address(kAudioDevicePropertyDeviceUID))
    }

    static func name(_ device: AudioObjectID) -> String? {
        string(device, address(kAudioObjectPropertyName)) ?? string(device, address(kAudioDevicePropertyDeviceNameCFString))
    }

    static func nominalSampleRate(_ device: AudioObjectID) -> Double? {
        get(device, address(kAudioDevicePropertyNominalSampleRate), initial: Float64(0))
    }

    static func isAlive(_ device: AudioObjectID) -> Bool {
        (get(device, address(kAudioDevicePropertyDeviceIsAlive), initial: UInt32(0)) ?? 0) != 0
    }

    /// Total channels of the device's streams in a scope (kAudioDevicePropertyStreamConfiguration).
    static func channelCount(_ device: AudioObjectID, input: Bool) -> Int {
        var addr = address(kAudioDevicePropertyStreamConfiguration, input ? kAudioObjectPropertyScopeInput : kAudioObjectPropertyScopeOutput)
        var size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(device, &addr, 0, nil, &size) == noErr,
              Int(size) >= MemoryLayout<AudioBufferList>.size else { return 0 }
        let raw = UnsafeMutableRawPointer.allocate(byteCount: Int(size), alignment: MemoryLayout<AudioBufferList>.alignment)
        defer { raw.deallocate() }
        guard AudioObjectGetPropertyData(device, &addr, 0, nil, &size, raw) == noErr else { return 0 }
        let list = UnsafeMutableAudioBufferListPointer(raw.assumingMemoryBound(to: AudioBufferList.self))
        return list.reduce(0) { $0 + Int($1.mNumberChannels) }
    }

    /// Device by UID; NULL / empty UID selects the system default for the direction.
    static func resolveDevice(uid: String?, input: Bool) -> AudioObjectID? {
        guard let uid, !uid.isEmpty else { return defaultDevice(input: input) }
        return deviceIDs().first { self.uid($0) == uid }
    }

    static func transportType(_ device: AudioObjectID) -> UInt32 {
        get(device, address(kAudioDevicePropertyTransportType), initial: UInt32(0)) ?? 0
    }

    /// Sub-device UIDs of an aggregate or multi-output device: the active sub-devices, then any other UID of the
    /// full list (sub-devices that are currently absent). Empty for other devices.
    static func subDeviceUIDs(_ device: AudioObjectID) -> [String] {
        var result: [String] = []
        for sub in array(device, address(kAudioAggregateDevicePropertyActiveSubDeviceList), initial: AudioObjectID(0)) {
            if let uid = uid(sub), !uid.isEmpty, !result.contains(uid) { result.append(uid) }
        }
        var addr = address(kAudioAggregateDevicePropertyFullSubDeviceList)
        var ref: Unmanaged<CFArray>?
        var size = UInt32(MemoryLayout<Unmanaged<CFArray>?>.size)
        let status = withUnsafeMutablePointer(to: &ref) { AudioObjectGetPropertyData(device, &addr, 0, nil, &size, $0) }
        if status == noErr, let ref {
            let full = ref.takeRetainedValue() as? [Any] ?? []
            for case let uid as String in full where !uid.isEmpty && !result.contains(uid) { result.append(uid) }
        }
        return result
    }

    static func processObjects() -> [AudioObjectID] {
        array(system, address(kAudioHardwarePropertyProcessObjectList), initial: AudioObjectID(0))
    }

    static func describe(_ status: OSStatus) -> String {
        let value = UInt32(bitPattern: status)
        let bytes = [UInt8((value >> 24) & 0xFF), UInt8((value >> 16) & 0xFF), UInt8((value >> 8) & 0xFF), UInt8(value & 0xFF)]
        if bytes.allSatisfy({ $0 >= 0x20 && $0 < 0x7F }), let text = String(bytes: bytes, encoding: .ascii) {
            return "\(status) '\(text)'"
        }
        return "\(status)"
    }

    /// Float32 interleaved linear PCM.
    static func floatFormat(sampleRate: Double, channels: UInt32) -> AudioStreamBasicDescription {
        AudioStreamBasicDescription(
            mSampleRate: sampleRate,
            mFormatID: kAudioFormatLinearPCM,
            mFormatFlags: kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked,
            mBytesPerPacket: 4 * channels,
            mFramesPerPacket: 1,
            mBytesPerFrame: 4 * channels,
            mChannelsPerFrame: channels,
            mBitsPerChannel: 32,
            mReserved: 0
        )
    }
}

/// Production device source.
struct CoreAudioDeviceSource: AudioDeviceSource {
    func devices() -> [RawAudioDevice] {
        HAL.deviceIDs().map { id in
            RawAudioDevice(
                id: id,
                uid: HAL.uid(id) ?? "",
                name: HAL.name(id) ?? "",
                inputChannels: HAL.channelCount(id, input: true),
                outputChannels: HAL.channelCount(id, input: false),
                sampleRate: HAL.nominalSampleRate(id) ?? 0,
                transportType: HAL.transportType(id),
                subDeviceUIDs: HAL.subDeviceUIDs(id)
            )
        }
    }

    func defaultInputID() -> UInt32? { HAL.defaultDevice(input: true) }
    func defaultOutputID() -> UInt32? { HAL.defaultDevice(input: false) }
}
