import Carbon.HIToolbox
import Foundation
import PolyglotteAudioCore

/// Global hotkeys through Carbon RegisterEventHotKey (no Accessibility permission needed).
/// Events are dispatched by the application's main event loop; callbacks run on the main thread.
final class HotkeyCenter: @unchecked Sendable {
    static let shared = HotkeyCenter()
    static let signature: OSType = 0x5047_4C54 // 'PGLT'

    private struct Entry {
        let reference: EventHotKeyRef
        let callback: PAHotkeyCallback
        let context: ClientContext
        let gate: CallbackGate
    }

    private let lock = NSLock()
    private var entries: [UInt32: Entry] = [:]
    private var nextID: UInt32 = 1
    private var handlerInstalled = false

    private static func onMain<T>(_ body: () -> T) -> T {
        Thread.isMainThread ? body() : DispatchQueue.main.sync(execute: body)
    }

    /// Positive id, or a negative PA_ERR_* / OSStatus.
    func register(keyCode: UInt32, modifiers: UInt32, callback: PAHotkeyCallback, context: ClientContext) -> Int32 {
        Self.onMain { registerOnMain(keyCode: keyCode, modifiers: modifiers, callback: callback, context: context) }
    }

    private func registerOnMain(keyCode: UInt32, modifiers: UInt32, callback: PAHotkeyCallback, context: ClientContext) -> Int32 {
        guard let gate = CallbackGate() else { return PAError.internalError.rawValue }
        if !installHandlerIfNeeded() { return PAError.internalError.rawValue }
        lock.lock()
        let id = nextID
        nextID += 1
        lock.unlock()
        guard id <= UInt32(Int32.max) else { return PAError.internalError.rawValue }

        var reference: EventHotKeyRef?
        let status = RegisterEventHotKey(keyCode, modifiers, EventHotKeyID(signature: Self.signature, id: id), GetApplicationEventTarget(), 0, &reference)
        guard status == noErr, let reference else {
            LastError.set("RegisterEventHotKey failed: \(HAL.describe(status)) (already used by another app?).")
            return status < 0 ? Int32(status) : PAError.internalError.rawValue
        }
        lock.lock()
        entries[id] = Entry(reference: reference, callback: callback, context: context, gate: gate)
        lock.unlock()
        return Int32(id)
    }

    /// PA_OK (also for unknown ids), PA_CLOSE_DEFERRED (from inside this hotkey's callback) or
    /// PA_ERR_CLOSE_TIMEOUT (the callback is still running: entry leaked, ctx must stay valid).
    func unregister(_ id: Int32) -> Int32 {
        guard id > 0 else { return PAError.ok.rawValue }
        lock.lock()
        let entry = entries.removeValue(forKey: UInt32(id))
        lock.unlock()
        guard let entry else { return PAError.ok.rawValue }
        entry.gate.close()
        let reference = SendableHotKeyRef(raw: entry.reference)
        if Thread.isMainThread {
            UnregisterEventHotKey(reference.raw)
        } else {
            // The gate already guarantees no more callbacks; never block on the main thread here.
            DispatchQueue.main.async { UnregisterEventHotKey(reference.raw) }
        }
        if entry.gate.currentThreadInside { return PACloseResult.deferred }
        if !entry.gate.waitIdle(timeoutMs: CallbackGate.clientCallbackTimeoutMs) {
            Leaks.keep(entry.gate)
            LastError.set("pa_hotkey_unregister: the hotkey callback did not return within \(CallbackGate.clientCallbackTimeoutMs) ms; its ctx must stay valid forever.")
            return PAError.closeTimeout.rawValue
        }
        return PAError.ok.rawValue
    }

    private func installHandlerIfNeeded() -> Bool {
        if handlerInstalled { return true }
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        let status = InstallEventHandler(GetApplicationEventTarget(), { _, event, _ -> OSStatus in
            guard let event else { return OSStatus(eventNotHandledErr) }
            var hotKeyID = EventHotKeyID()
            let status = GetEventParameter(
                event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID),
                nil, MemoryLayout<EventHotKeyID>.size, nil, &hotKeyID
            )
            guard status == noErr, hotKeyID.signature == HotkeyCenter.signature else { return OSStatus(eventNotHandledErr) }
            HotkeyCenter.shared.fire(hotKeyID.id)
            return noErr
        }, 1, &spec, nil, nil)
        handlerInstalled = status == noErr
        if !handlerInstalled { LastError.set("InstallEventHandler failed: \(HAL.describe(status)).") }
        return handlerInstalled
    }

    private func fire(_ id: UInt32) {
        lock.lock()
        let entry = entries[id]
        lock.unlock()
        guard let entry, entry.gate.enter() else { return }
        defer { entry.gate.leave() }
        entry.callback(entry.context.raw, Int32(id))
    }
}

private struct SendableHotKeyRef: @unchecked Sendable {
    let raw: EventHotKeyRef
}
