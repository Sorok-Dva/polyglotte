import Foundation

/// A Core Audio device as read from the HAL (or from a fake source in tests).
public struct RawAudioDevice: Sendable, Equatable {
    public var id: UInt32
    public var uid: String
    public var name: String
    public var inputChannels: Int
    public var outputChannels: Int
    public var sampleRate: Double
    /// kAudioDevicePropertyTransportType (FourCC), 0 when unknown.
    public var transportType: UInt32
    /// UIDs of the sub-devices of an aggregate / multi-output device (empty otherwise).
    public var subDeviceUIDs: [String]

    public init(
        id: UInt32, uid: String, name: String, inputChannels: Int, outputChannels: Int, sampleRate: Double,
        transportType: UInt32 = 0, subDeviceUIDs: [String] = []
    ) {
        self.id = id
        self.uid = uid
        self.name = name
        self.inputChannels = inputChannels
        self.outputChannels = outputChannels
        self.sampleRate = sampleRate
        self.transportType = transportType
        self.subDeviceUIDs = subDeviceUIDs
    }
}

/// Names of the transport types exposed in the JSON ("builtin", "usb", "bluetooth", "virtual", "aggregate",
/// "unknown"). Values are the CoreAudio FourCCs (kAudioDeviceTransportType*), spelled out so that this target
/// stays free of Core Audio.
public enum TransportType {
    public static func fourCC(_ text: String) -> UInt32 {
        text.utf8.reduce(0) { ($0 << 8) | UInt32($1) }
    }

    public static func name(_ code: UInt32) -> String {
        switch code {
        case fourCC("bltn"): return "builtin"
        case fourCC("usb "): return "usb"
        case fourCC("blue"), fourCC("blea"): return "bluetooth"
        case fourCC("virt"): return "virtual"
        case fourCC("grup"), fourCC("fgrp"): return "aggregate"
        default: return "unknown"
        }
    }
}

/// Injectable device source (Core Audio in production, fakes in tests).
public protocol AudioDeviceSource {
    func devices() -> [RawAudioDevice]
    func defaultInputID() -> UInt32?
    func defaultOutputID() -> UInt32?
}

/// One element of the `pa_devices_json` array.
public struct DeviceListEntry: Codable, Equatable, Sendable {
    public var uid: String
    public var name: String
    public var isInput: Bool
    public var isOutput: Bool
    public var sampleRate: Double
    /// max(inputChannels, outputChannels): convenient for single-direction devices.
    public var channels: Int
    public var inputChannels: Int
    public var outputChannels: Int
    public var isDefaultInput: Bool
    public var isDefaultOutput: Bool
    /// "builtin", "usb", "bluetooth", "virtual", "aggregate" or "unknown" (ABI 3).
    public var transportType: String
    /// Sub-device UIDs of an aggregate or multi-output device, else empty (ABI 3). A device whose sub-devices
    /// include a virtual cable must be treated as that cable by the client.
    public var subDeviceUids: [String]
}

public enum DeviceList {
    /// UID prefix of the private aggregate devices created by this library (never listed).
    public static let privateUIDPrefix = "com.sorokdva.polyglotte."

    /// The exact JSON keys of a device entry, for tests and documentation.
    public static let jsonKeys: Set<String> = [
        "uid", "name", "isInput", "isOutput", "sampleRate", "channels",
        "inputChannels", "outputChannels", "isDefaultInput", "isDefaultOutput",
        "transportType", "subDeviceUids",
    ]

    public static func entries(from source: AudioDeviceSource) -> [DeviceListEntry] {
        let defaultIn = source.defaultInputID()
        let defaultOut = source.defaultOutputID()
        return source.devices().compactMap { device in
            if device.uid.isEmpty || device.uid.hasPrefix(privateUIDPrefix) { return nil }
            let inputs = max(0, device.inputChannels)
            let outputs = max(0, device.outputChannels)
            if inputs == 0 && outputs == 0 { return nil }
            return DeviceListEntry(
                uid: device.uid,
                name: device.name.isEmpty ? device.uid : device.name,
                isInput: inputs > 0,
                isOutput: outputs > 0,
                sampleRate: device.sampleRate.isFinite && device.sampleRate > 0 ? device.sampleRate : 0,
                channels: max(inputs, outputs),
                inputChannels: inputs,
                outputChannels: outputs,
                isDefaultInput: inputs > 0 && defaultIn == device.id,
                isDefaultOutput: outputs > 0 && defaultOut == device.id,
                transportType: TransportType.name(device.transportType),
                subDeviceUids: device.subDeviceUIDs.filter { !$0.isEmpty && $0 != device.uid }
            )
        }
    }

    /// JSON array (UTF-8, sorted keys). Never throws: "[]" on encoder failure.
    public static func json(from source: AudioDeviceSource) -> String {
        encode(entries(from: source))
    }

    public static func encode<T: Encodable>(_ value: T) -> String {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        guard let data = try? encoder.encode(value), let text = String(data: data, encoding: .utf8) else { return "[]" }
        return text
    }
}
