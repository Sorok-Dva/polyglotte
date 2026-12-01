import AVFoundation
import Foundation
import PolyglotteAudioCore

enum Permissions {
    /// Microphone TCC status (never prompts).
    static func microphone() -> PAPermission {
        PAPermission.fromAVAuthorizationStatus(AVCaptureDevice.authorizationStatus(for: .audio).rawValue)
    }

    /// Shows the macOS microphone prompt if not determined yet. The host app needs NSMicrophoneUsageDescription.
    static func requestMicrophone(_ callback: PAPermissionCallback, _ context: ClientContext) {
        AVCaptureDevice.requestAccess(for: .audio) { granted in
            callback(context.raw, granted ? PAPermission.authorized.rawValue : PAPermission.denied.rawValue)
        }
    }

    /// "Audio capture" (process tap) TCC status. There is no public API: TCCAccessPreflight is looked up
    /// at run time (never prompts); unknown when the symbol is unavailable.
    static func audioCapture() -> PAPermission {
        guard let tcc = dlopen("/System/Library/PrivateFrameworks/TCC.framework/Versions/A/TCC", RTLD_NOW),
              let symbol = dlsym(tcc, "TCCAccessPreflight") else { return .unknown }
        // int TCCAccessPreflight(CFStringRef service, CFDictionaryRef options): C int = Int32.
        typealias Preflight = @convention(c) (CFString, CFDictionary?) -> Int32
        let preflight = unsafeBitCast(symbol, to: Preflight.self)
        return PAPermission.fromTCCPreflight(Int(preflight("kTCCServiceAudioCapture" as CFString, nil)))
    }
}
