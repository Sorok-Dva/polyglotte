import AudioToolbox
import CoreAudio
import Foundation
import PolyglotteAudioCore

struct OpenFailure: Error {
    let code: PAError
    let message: String
    /// Core Audio status behind the failure, when there is one.
    var osStatus: OSStatus? = nil
}

/// Helpers for the HAL output unit (kAudioUnitSubType_HALOutput), used for both capture and render.
enum AUHAL {
    static func make() throws(OpenFailure) -> AudioUnit {
        var description = AudioComponentDescription(
            componentType: kAudioUnitType_Output,
            componentSubType: kAudioUnitSubType_HALOutput,
            componentManufacturer: kAudioUnitManufacturer_Apple,
            componentFlags: 0,
            componentFlagsMask: 0
        )
        guard let component = AudioComponentFindNext(nil, &description) else {
            throw OpenFailure(code: .audioUnit, message: "HAL output audio unit not found.")
        }
        var unit: AudioUnit?
        let status = AudioComponentInstanceNew(component, &unit)
        guard status == noErr, let unit else {
            throw OpenFailure(code: .audioUnit, message: "AudioComponentInstanceNew failed: \(HAL.describe(status)).")
        }
        return unit
    }

    static func set<T>(_ unit: AudioUnit, _ property: AudioUnitPropertyID, _ scope: AudioUnitScope, _ element: AudioUnitElement, _ value: T, _ what: String) throws(OpenFailure) {
        var copy = value
        let status = withUnsafePointer(to: &copy) {
            AudioUnitSetProperty(unit, property, scope, element, $0, UInt32(MemoryLayout<T>.size))
        }
        guard status == noErr else {
            throw OpenFailure(code: .audioUnit, message: "AudioUnitSetProperty(\(what)) failed: \(HAL.describe(status)).")
        }
    }

    static func get<T>(_ unit: AudioUnit, _ property: AudioUnitPropertyID, _ scope: AudioUnitScope, _ element: AudioUnitElement, initial: T) -> T? {
        var value = initial
        var size = UInt32(MemoryLayout<T>.size)
        let status = withUnsafeMutablePointer(to: &value) { AudioUnitGetProperty(unit, property, scope, element, $0, &size) }
        return status == noErr ? value : nil
    }

    static func check(_ status: OSStatus, _ what: String) throws(OpenFailure) {
        guard status == noErr else {
            throw OpenFailure(code: .audioUnit, message: "\(what) failed: \(HAL.describe(status)).")
        }
    }

    static func dispose(_ unit: AudioUnit?) {
        guard let unit else { return }
        AudioOutputUnitStop(unit)
        AudioUnitUninitialize(unit)
        AudioComponentInstanceDispose(unit)
    }
}
