import CPolyglotteSupport
import Foundation
import PolyglotteAudioCore

/// Swift face of the C `pgl_gate` (lock-free, usable on the real-time thread).
final class CallbackGate: @unchecked Sendable {
    /// Bound for callbacks that run on client-visible threads (events, device notifications,
    /// hotkeys): such a callback may block on the very thread that is closing.
    static let clientCallbackTimeoutMs: Int32 = 3000

    private let raw: OpaquePointer

    init?() {
        guard let gate = pgl_gate_create() else { return nil }
        raw = gate
    }

    deinit { pgl_gate_destroy(raw) }

    @inline(__always) func enter() -> Bool { pgl_gate_enter(raw) }
    @inline(__always) func leave() { pgl_gate_leave(raw) }
    func close() { pgl_gate_close(raw) }
    var isClosed: Bool { pgl_gate_is_closed(raw) }
    var currentThreadInside: Bool { pgl_gate_current_thread_inside(raw) }

    /// Bounded wait. False on timeout: the caller must then keep alive everything a running
    /// callback may still touch (see `Leaks`).
    func waitIdle(timeoutMs: Int32) -> Bool { pgl_gate_wait_idle(raw, timeoutMs) }

    /// Unbounded wait. Only for audio callbacks whose source Core Audio has already stopped
    /// (AudioOutputUnitStop / AudioDeviceStop): what is left in flight is finishing.
    func waitIdleForever() { _ = pgl_gate_wait_idle(raw, -1) }
}

/// Objects deliberately kept alive forever because a client callback did not return in time
/// during close: freeing them could be a use-after-free once that callback resumes.
enum Leaks {
    private static let lock = NSLock()
    nonisolated(unsafe) private static var kept: [AnyObject] = []

    static func keep(_ object: AnyObject) {
        lock.lock()
        kept.append(object)
        lock.unlock()
    }

    static var count: Int {
        lock.lock()
        defer { lock.unlock() }
        return kept.count
    }
}

/// Opaque client context pointer (owned by the .NET side; we only pass it back).
struct ClientContext: @unchecked Sendable {
    let raw: UnsafeMutableRawPointer?
}

enum LastError {
    static func set(_ message: String) { pgl_support_set_error(message) }
    static func clear() { pgl_support_clear_error() }
}

/// Delivers PA_EVENT_* notifications on a dedicated serial queue, through the handle's event gate.
/// The queue only runs client callbacks, so a stuck client never blocks the handle's own work queue.
final class EventSink: @unchecked Sendable {
    private let callback: PAEventCallback?
    private let context: ClientContext
    private let gate: CallbackGate
    private let queue: DispatchQueue

    init(callback: PAEventCallback?, context: ClientContext, gate: CallbackGate, label: String) {
        self.callback = callback
        self.context = context
        self.gate = gate
        self.queue = DispatchQueue(label: label + ".events")
    }

    func post(_ event: PAEvent, _ message: String) {
        guard callback != nil else { return }
        queue.async { [self] in
            guard let callback, gate.enter() else { return }
            defer { gate.leave() }
            message.withCString { callback(context.raw, event.rawValue, $0) }
        }
    }
}

/// The two gates of an audio handle: real-time audio callbacks and event callbacks.
struct HandleGates: @unchecked Sendable {
    let audio: CallbackGate
    let event: CallbackGate

    static func make() -> HandleGates? {
        guard let audio = CallbackGate(), let event = CallbackGate() else { return nil }
        return HandleGates(audio: audio, event: event)
    }
}

/// Base of every audio handle: gates + serial work queue + idempotent close that never deadlocks
/// when called from inside one of the handle's own callbacks.
class GatedHandle: PAClosable, @unchecked Sendable {
    let gates: HandleGates
    /// Internal work only (Core Audio listeners, tap rebuilds); never runs client code.
    let queue: DispatchQueue
    private let teardownLock = NSLock()
    private var tornDown = false
    /// Bound on the wait for event callbacks during close (lowered by tests).
    var eventTimeoutMs = CallbackGate.clientCallbackTimeoutMs

    var audioGate: CallbackGate { gates.audio }
    var eventGate: CallbackGate { gates.event }

    init(gates: HandleGates, queue: DispatchQueue) {
        self.gates = gates
        self.queue = queue
    }

    /// PA_OK, PA_CLOSE_DEFERRED (called from one of our callbacks) or PA_ERR_CLOSE_TIMEOUT.
    final func close() -> Int32 {
        audioGate.close() // from now on no callback starts
        eventGate.close()
        if audioGate.currentThreadInside || eventGate.currentThreadInside {
            // Called from our own callback: finish elsewhere. The current callback is the only one
            // still allowed to run; the background teardown waits for it.
            DispatchQueue.global(qos: .userInitiated).async { [self] in _ = finishClose() }
            return PACloseResult.deferred
        }
        return finishClose()
    }

    private func finishClose() -> Int32 {
        teardownLock.lock()
        let already = tornDown
        tornDown = true
        teardownLock.unlock()
        if already { return PAError.ok.rawValue }
        teardown() // stops Core Audio and waits (unbounded) for the audio callbacks
        audioGate.waitIdleForever()
        if !eventGate.waitIdle(timeoutMs: eventTimeoutMs) {
            Leaks.keep(self)
            LastError.set("close: an event callback did not return within \(eventTimeoutMs) ms; the handle is leaked and its ctx must stay valid forever.")
            return PAError.closeTimeout.rawValue
        }
        return PAError.ok.rawValue
    }

    /// Subclasses stop their audio objects here, then wait for `audioGate` (unbounded: Core Audio
    /// has stopped the source). Called once, never on an audio thread nor an event queue.
    func teardown() {}
}
