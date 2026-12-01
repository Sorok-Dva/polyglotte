// C ABI of libPolyglotteAudioMac. Every function here is declared in include/polyglotte_audio.h.
// Rules: no force unwrap, no throwing across the boundary, NULL-tolerant arguments, idempotent closes.
import CoreAudio
import CPolyglotteSupport
import Foundation
import PolyglotteAudioCore

public typealias PAAudioCallback = @convention(c) (UnsafeMutableRawPointer?, UnsafePointer<Float>?, Int32, Int32, Double) -> Void
public typealias PAPullCallback = @convention(c) (UnsafeMutableRawPointer?, UnsafeMutablePointer<Float>?, Int32, Int32) -> Void
public typealias PAEventCallback = @convention(c) (UnsafeMutableRawPointer?, Int32, UnsafePointer<CChar>?) -> Void
public typealias PANotifyCallback = @convention(c) (UnsafeMutableRawPointer?) -> Void
public typealias PAPermissionCallback = @convention(c) (UnsafeMutableRawPointer?, Int32) -> Void
public typealias PAHotkeyCallback = @convention(c) (UnsafeMutableRawPointer?, Int32) -> Void

/// Bumped on any incompatible change of polyglotte_audio.h.
public let paABIVersion: Int32 = 4

let handles = HandleRegistry()

private func write(_ pointer: UnsafeMutablePointer<Int32>?, _ value: Int32) {
    pointer?.pointee = value
}

// MARK: - General

@_cdecl("pa_abi_version")
public func pa_abi_version() -> Int32 { paABIVersion }

@_cdecl("pa_free")
public func pa_free(_ pointer: UnsafeMutableRawPointer?) {
    free(pointer)
}

@_cdecl("pa_last_error")
public func pa_last_error() -> UnsafeMutablePointer<CChar>? {
    pgl_support_copy_error()
}

// MARK: - Devices

@_cdecl("pa_devices_json")
public func pa_devices_json() -> UnsafeMutablePointer<CChar>? {
    CStrings.copy(DeviceList.json(from: CoreAudioDeviceSource()))
}

@_cdecl("pa_set_devices_changed_callback")
public func pa_set_devices_changed_callback(_ callback: PANotifyCallback?, _ context: UnsafeMutableRawPointer?) -> Int32 {
    LastError.clear()
    return DeviceChangeMonitor.shared.set(callback: callback, context: ClientContext(raw: context))
}

// MARK: - Microphone

@_cdecl("pa_mic_permission_status")
public func pa_mic_permission_status() -> Int32 {
    Permissions.microphone().rawValue
}

@_cdecl("pa_mic_request_permission")
public func pa_mic_request_permission(_ callback: PAPermissionCallback?, _ context: UnsafeMutableRawPointer?) {
    guard let callback else { return }
    Permissions.requestMicrophone(callback, ClientContext(raw: context))
}

@_cdecl("pa_mic_open")
public func pa_mic_open(
    _ uid: UnsafePointer<CChar>?, _ callback: PAAudioCallback?, _ eventCallback: PAEventCallback?,
    _ context: UnsafeMutableRawPointer?, _ errorOut: UnsafeMutablePointer<Int32>?
) -> UnsafeMutableRawPointer? {
    LastError.clear()
    guard let callback else {
        LastError.set("pa_mic_open: callback is NULL.")
        write(errorOut, PAError.invalidArgument.rawValue)
        return nil
    }
    do throws(OpenFailure) {
        let handle = try MicHandle.open(uid: CStrings.read(uid), callback: callback, eventCallback: eventCallback, context: ClientContext(raw: context))
        write(errorOut, PAError.ok.rawValue)
        return HandleRegistry.pointer(for: handles.insert(handle))
    } catch {
        LastError.set(error.message)
        write(errorOut, error.code.rawValue)
        return nil
    }
}

@_cdecl("pa_mic_close")
public func pa_mic_close(_ handle: UnsafeMutableRawPointer?) -> Int32 {
    LastError.clear()
    return handles.close(HandleRegistry.id(for: handle), as: MicHandle.self) ?? PAError.ok.rawValue
}

/// Rate and channel count actually delivered by an open microphone (0 when the handle is invalid).
@_cdecl("pa_mic_format")
public func pa_mic_format(_ handle: UnsafeMutableRawPointer?, _ sampleRate: UnsafeMutablePointer<Double>?, _ channels: UnsafeMutablePointer<Int32>?) -> Int32 {
    guard let mic = handles.lookup(HandleRegistry.id(for: handle), as: MicHandle.self) else {
        sampleRate?.pointee = 0
        channels?.pointee = 0
        return PAError.invalidArgument.rawValue
    }
    sampleRate?.pointee = mic.sampleRate
    channels?.pointee = Int32(clamping: mic.channels)
    return PAError.ok.rawValue
}

// MARK: - Output

@_cdecl("pa_out_open")
public func pa_out_open(
    _ uid: UnsafePointer<CChar>?, _ sampleRate: Double, _ channels: Int32, _ pull: PAPullCallback?,
    _ eventCallback: PAEventCallback?, _ context: UnsafeMutableRawPointer?, _ errorOut: UnsafeMutablePointer<Int32>?
) -> UnsafeMutableRawPointer? {
    LastError.clear()
    guard let pull else {
        LastError.set("pa_out_open: pull callback is NULL.")
        write(errorOut, PAError.invalidArgument.rawValue)
        return nil
    }
    do throws(OpenFailure) {
        let handle = try OutHandle.open(
            uid: CStrings.read(uid), sampleRate: sampleRate, channels: channels, pull: pull,
            eventCallback: eventCallback, context: ClientContext(raw: context)
        )
        write(errorOut, PAError.ok.rawValue)
        return HandleRegistry.pointer(for: handles.insert(handle))
    } catch {
        LastError.set(error.message)
        write(errorOut, error.code.rawValue)
        return nil
    }
}

@_cdecl("pa_out_close")
public func pa_out_close(_ handle: UnsafeMutableRawPointer?) -> Int32 {
    LastError.clear()
    return handles.close(HandleRegistry.id(for: handle), as: OutHandle.self) ?? PAError.ok.rawValue
}

// MARK: - Process tap

@_cdecl("pa_tap_permission_status")
public func pa_tap_permission_status() -> Int32 {
    Permissions.audioCapture().rawValue
}

@_cdecl("pa_tap_open_bundle_prefix")
public func pa_tap_open_bundle_prefix(
    _ prefix: UnsafePointer<CChar>?, _ callback: PAAudioCallback?, _ eventCallback: PAEventCallback?,
    _ context: UnsafeMutableRawPointer?, _ status: UnsafeMutablePointer<Int32>?
) -> UnsafeMutableRawPointer? {
    openTap("pa_tap_open_bundle_prefix", prefix, TapOptions(), callback, eventCallback, context, status)
}

@_cdecl("pa_tap_open_bundle_prefix_ex")
public func pa_tap_open_bundle_prefix_ex(
    _ prefix: UnsafePointer<CChar>?, _ options: UInt32, _ callback: PAAudioCallback?, _ eventCallback: PAEventCallback?,
    _ context: UnsafeMutableRawPointer?, _ status: UnsafeMutablePointer<Int32>?
) -> UnsafeMutableRawPointer? {
    guard let parsed = TapOptions.parse(options) else {
        LastError.clear()
        LastError.set("pa_tap_open_bundle_prefix_ex: unknown option bits 0x\(String(options, radix: 16)).")
        write(status, PATapStatus.error.rawValue)
        return nil
    }
    return openTap("pa_tap_open_bundle_prefix_ex", prefix, parsed, callback, eventCallback, context, status)
}

private func openTap(
    _ name: String, _ prefix: UnsafePointer<CChar>?, _ options: TapOptions, _ callback: PAAudioCallback?,
    _ eventCallback: PAEventCallback?, _ context: UnsafeMutableRawPointer?, _ status: UnsafeMutablePointer<Int32>?
) -> UnsafeMutableRawPointer? {
    LastError.clear()
    guard let callback, let text = BundlePrefixMatcher.normalize(CStrings.read(prefix)) else {
        LastError.set("\(name): prefix and callback are required.")
        write(status, PATapStatus.error.rawValue)
        return nil
    }
    let (handle, result, message) = TapHandle.open(
        prefix: text, options: options, callback: callback, eventCallback: eventCallback, context: ClientContext(raw: context)
    )
    write(status, result.rawValue)
    if !message.isEmpty { LastError.set(message) }
    guard let handle else { return nil }
    return HandleRegistry.pointer(for: handles.insert(handle))
}

/// 1 attached, 0 waiting for a process, PA_ERR_INVALID_ARG for an unknown handle.
@_cdecl("pa_tap_is_attached")
public func pa_tap_is_attached(_ handle: UnsafeMutableRawPointer?) -> Int32 {
    guard let tap = handles.lookup(HandleRegistry.id(for: handle), as: TapHandle.self) else { return PAError.invalidArgument.rawValue }
    return tap.isAttached ? 1 : 0
}

@_cdecl("pa_tap_close")
public func pa_tap_close(_ handle: UnsafeMutableRawPointer?) -> Int32 {
    LastError.clear()
    return handles.close(HandleRegistry.id(for: handle), as: TapHandle.self) ?? PAError.ok.rawValue
}

@_cdecl("pa_tap_dry_run_json")
public func pa_tap_dry_run_json(_ prefix: UnsafePointer<CChar>?) -> UnsafeMutablePointer<CChar>? {
    let text = BundlePrefixMatcher.normalize(CStrings.read(prefix)) ?? ""
    let report = BundlePrefixMatcher.dryRun(
        text.isEmpty ? [] : AudioProcesses.candidates(), prefix: text, excludingPID: getpid(), permission: Permissions.audioCapture()
    )
    return CStrings.copy(DeviceList.encode(report))
}

// MARK: - Keychain

@_cdecl("pa_keychain_save")
public func pa_keychain_save(_ service: UnsafePointer<CChar>?, _ account: UnsafePointer<CChar>?, _ value: UnsafePointer<CChar>?) -> Int32 {
    guard let service = CStrings.read(service), let account = CStrings.read(account), let value = CStrings.read(value) else {
        return PAError.invalidArgument.rawValue
    }
    return Keychain.save(service: service, account: account, value: value)
}

@_cdecl("pa_keychain_load")
public func pa_keychain_load(_ service: UnsafePointer<CChar>?, _ account: UnsafePointer<CChar>?, _ status: UnsafeMutablePointer<Int32>?) -> UnsafeMutablePointer<CChar>? {
    guard let service = CStrings.read(service), let account = CStrings.read(account) else {
        write(status, PAError.invalidArgument.rawValue)
        return nil
    }
    let (value, result) = Keychain.load(service: service, account: account)
    write(status, result)
    guard let value else { return nil }
    return CStrings.copy(value)
}

@_cdecl("pa_keychain_delete")
public func pa_keychain_delete(_ service: UnsafePointer<CChar>?, _ account: UnsafePointer<CChar>?) -> Int32 {
    guard let service = CStrings.read(service), let account = CStrings.read(account) else {
        return PAError.invalidArgument.rawValue
    }
    return Keychain.delete(service: service, account: account)
}

// MARK: - Hotkeys

@_cdecl("pa_hotkey_register")
public func pa_hotkey_register(_ keyCode: UInt32, _ modifiers: UInt32, _ callback: PAHotkeyCallback?, _ context: UnsafeMutableRawPointer?) -> Int32 {
    guard let callback else { return PAError.invalidArgument.rawValue }
    return HotkeyCenter.shared.register(keyCode: keyCode, modifiers: modifiers, callback: callback, context: ClientContext(raw: context))
}

@_cdecl("pa_hotkey_unregister")
public func pa_hotkey_unregister(_ id: Int32) -> Int32 {
    LastError.clear()
    return HotkeyCenter.shared.unregister(id)
}
