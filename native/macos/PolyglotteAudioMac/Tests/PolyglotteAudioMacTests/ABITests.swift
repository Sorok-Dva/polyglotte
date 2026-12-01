import CoreAudio
import CPolyglotteSupport
import Foundation
import PolyglotteAudioCore
@testable import PolyglotteAudioMac
import XCTest

/// Exercises the exported C functions on paths that never open the microphone, never start a
/// process tap, never play audio and never touch the keychain (safe over ssh / in CI).
final class ABITests: XCTestCase {
    private func take(_ pointer: UnsafeMutablePointer<CChar>?) -> String? {
        guard let pointer else { return nil }
        defer { pa_free(pointer) }
        return String(cString: pointer)
    }

    func testDevicesJsonIsAnArrayWithTheDocumentedKeys() throws {
        let json = try XCTUnwrap(take(pa_devices_json()))
        let items = try XCTUnwrap(try JSONSerialization.jsonObject(with: Data(json.utf8)) as? [[String: Any]])
        for item in items { XCTAssertEqual(Set(item.keys), DeviceList.jsonKeys) }
    }

    func testFreeNullIsHarmless() {
        pa_free(nil)
    }

    func testClosingUnknownOrNullHandlesIsANoOp() {
        let bogus = UnsafeMutableRawPointer(bitPattern: 0xDEAD_BEEF)
        for _ in 0..<3 {
            XCTAssertEqual(pa_mic_close(nil), 0)
            XCTAssertEqual(pa_mic_close(bogus), 0)
            XCTAssertEqual(pa_out_close(nil), 0)
            XCTAssertEqual(pa_out_close(bogus), 0)
            XCTAssertEqual(pa_tap_close(nil), 0)
            XCTAssertEqual(pa_tap_close(bogus), 0)
            XCTAssertEqual(pa_hotkey_unregister(0), 0)
            XCTAssertEqual(pa_hotkey_unregister(-5), 0)
            XCTAssertEqual(pa_hotkey_unregister(123_456), 0)
        }
        XCTAssertEqual(pa_tap_is_attached(bogus), PAError.invalidArgument.rawValue)
        var rate = 1.0
        var channels: Int32 = 1
        XCTAssertEqual(pa_mic_format(bogus, &rate, &channels), PAError.invalidArgument.rawValue)
        XCTAssertEqual(rate, 0)
        XCTAssertEqual(channels, 0)
    }

    func testOpenWithUnknownDeviceFailsCleanly() throws {
        let audio: PAAudioCallback = { _, _, _, _, _ in }
        let pull: PAPullCallback = { _, _, _, _ in }
        var error: Int32 = 99
        XCTAssertNil(pa_mic_open("no-such-device-uid", audio, nil, nil, &error))
        XCTAssertEqual(error, PAError.deviceNotFound.rawValue)
        XCTAssertNotNil(take(pa_last_error()))

        error = 99
        XCTAssertNil(pa_out_open("no-such-device-uid", 48_000, 2, pull, nil, nil, &error))
        XCTAssertEqual(error, PAError.deviceNotFound.rawValue)

        // NULL error pointers are tolerated.
        XCTAssertNil(pa_mic_open("no-such-device-uid", audio, nil, nil, nil))
    }

    func testOpenWithInvalidArgumentsFails() {
        let pull: PAPullCallback = { _, _, _, _ in }
        var error: Int32 = 99
        XCTAssertNil(pa_mic_open(nil, nil, nil, nil, &error))
        XCTAssertEqual(error, PAError.invalidArgument.rawValue)
        for (rate, channels) in [(0.0, 2), (48_000.0, 0), (.nan, 2), (48_000.0, 99), (-1.0, 1)] as [(Double, Int32)] {
            error = 99
            XCTAssertNil(pa_out_open(nil, rate, channels, pull, nil, nil, &error))
            XCTAssertEqual(error, PAError.invalidArgument.rawValue, "\(rate) Hz / \(channels) ch")
        }
        error = 99
        XCTAssertNil(pa_out_open(nil, 48_000, 2, nil, nil, nil, &error))
        XCTAssertEqual(error, PAError.invalidArgument.rawValue)
    }

    func testTapOpenRejectsEmptyPrefixWithoutTouchingCoreAudio() {
        let audio: PAAudioCallback = { _, _, _, _, _ in }
        var status: Int32 = 99
        XCTAssertNil(pa_tap_open_bundle_prefix("   ", audio, nil, nil, &status))
        XCTAssertEqual(status, PATapStatus.error.rawValue)
        status = 99
        XCTAssertNil(pa_tap_open_bundle_prefix("com.hnc.Discord", nil, nil, nil, &status))
        XCTAssertEqual(status, PATapStatus.error.rawValue)
    }

    /// Rejected before any Core Audio call: unknown option bits, empty prefix, missing callback.
    func testTapOpenExRejectsBadArgumentsWithoutTouchingCoreAudio() throws {
        let audio: PAAudioCallback = { _, _, _, _, _ in }
        var status: Int32 = 99
        XCTAssertNil(pa_tap_open_bundle_prefix_ex("com.hnc.Discord", 0x80, audio, nil, nil, &status))
        XCTAssertEqual(status, PATapStatus.error.rawValue)
        XCTAssertTrue(try XCTUnwrap(take(pa_last_error())).contains("unknown option"))
        status = 99
        XCTAssertNil(pa_tap_open_bundle_prefix_ex("", TapOptions.muteFlag, audio, nil, nil, &status))
        XCTAssertEqual(status, PATapStatus.error.rawValue)
        status = 99
        XCTAssertNil(pa_tap_open_bundle_prefix_ex("com.hnc.Discord", TapOptions.muteFlag, nil, nil, nil, &status))
        XCTAssertEqual(status, PATapStatus.error.rawValue)
    }

    /// PA_TAP_OPTION_MUTE is the only way to mute: the plain open keeps the user hearing the app.
    func testTapMuteBehaviorFollowsTheOption() {
        XCTAssertEqual(TapSession.muteBehavior(for: TapOptions()), .unmuted)
        XCTAssertEqual(TapSession.muteBehavior(for: TapOptions(muted: false)), .unmuted)
        XCTAssertEqual(TapSession.muteBehavior(for: TapOptions(muted: true)), .muted)
        XCTAssertEqual(TapOptions.parse(TapOptions.muteFlag).map { TapSession.muteBehavior(for: $0) }, .muted)
    }

    func testTapDryRunJson() throws {
        let json = try XCTUnwrap(take(pa_tap_dry_run_json("com.example.NoSuchApp.\(UUID().uuidString)")))
        let report = try JSONDecoder().decode(TapDryRunReport.self, from: Data(json.utf8))
        XCTAssertTrue(report.matchedObjectIDs.isEmpty)
        XCTAssertEqual(report.processes.filter(\.matched).count, 0)
        let empty = try XCTUnwrap(take(pa_tap_dry_run_json(nil)))
        XCTAssertTrue(empty.contains("\"processes\":[]"))
    }

    /// The tap's cheap poll path (bundle ID first, cache) selects the same processes as the full
    /// dry run on the live HAL (reads only; Discord may or may not be running).
    func testLazyPollPathAgreesWithDryRun() {
        // (By design the lazy path ignores the enclosing app / parents of processes that do have a
        // bundle ID of their own; Discord's helpers all carry com.hnc.Discord.* IDs.)
        let prefix = "com.hnc.Discord"
        let full = BundlePrefixMatcher.matchingObjectIDs(AudioProcesses.candidates(), prefix: prefix, excludingPID: getpid())
        let cache = ProcessMatchCache()
        let lazy = cache.matchingIDs(objects: HAL.processObjects()) { AudioProcesses.verdict(for: $0, prefix: prefix) }
        XCTAssertEqual(lazy, full)
        // Second poll on an unchanged list: same answer from the cache.
        XCTAssertEqual(cache.matchingIDs(objects: HAL.processObjects()) { AudioProcesses.verdict(for: $0, prefix: prefix) }, lazy)
    }

    func testKeychainArgumentValidation() {
        XCTAssertEqual(pa_keychain_save(nil, "a", "v"), PAError.invalidArgument.rawValue)
        XCTAssertEqual(pa_keychain_delete("s", nil), PAError.invalidArgument.rawValue)
        var status: Int32 = 0
        XCTAssertNil(pa_keychain_load(nil, nil, &status))
        XCTAssertEqual(status, PAError.invalidArgument.rawValue)
        XCTAssertEqual(pa_hotkey_register(46, 0x1800, nil, nil), PAError.invalidArgument.rawValue)
    }

    func testPermissionStatusesAreInRange() {
        XCTAssertTrue((0...2).contains(pa_mic_permission_status()))
        XCTAssertTrue((0...2).contains(pa_tap_permission_status()))
        XCTAssertEqual(pa_abi_version(), 4)
    }

    func testChannelMap() {
        XCTAssertEqual(OutHandle.channelMap(clientChannels: 1, deviceChannels: 2), [0, 0])
        XCTAssertEqual(OutHandle.channelMap(clientChannels: 2, deviceChannels: 4), [0, 1, -1, -1])
        XCTAssertEqual(OutHandle.channelMap(clientChannels: 2, deviceChannels: 2), [0, 1])
        XCTAssertEqual(OutHandle.channelMap(clientChannels: 2, deviceChannels: 0), [])
    }

    /// Opt-in only (PA_TEST_KEYCHAIN=1): the keychain may show UI when not run from a logged-in GUI session.
    func testKeychainRoundTrip() throws {
        try XCTSkipUnless(ProcessInfo.processInfo.environment["PA_TEST_KEYCHAIN"] == "1", "set PA_TEST_KEYCHAIN=1 to run")
        let service = "com.sorokdva.polyglotte.tests"
        let account = UUID().uuidString
        XCTAssertEqual(pa_keychain_save(service, account, "secret é"), 0)
        XCTAssertEqual(pa_keychain_save(service, account, "secret 2"), 0)
        var status: Int32 = 1
        XCTAssertEqual(take(pa_keychain_load(service, account, &status)), "secret 2")
        XCTAssertEqual(status, 0)
        XCTAssertEqual(pa_keychain_delete(service, account), 0)
        XCTAssertEqual(pa_keychain_delete(service, account), 0)
        XCTAssertNil(pa_keychain_load(service, account, &status))
        XCTAssertEqual(status, -25300) // errSecItemNotFound
    }
}

/// Close of a handle whose event callback is stuck / re-entrant.
final class GatedHandleCloseTests: XCTestCase {
    private final class FakeHandle: GatedHandle, @unchecked Sendable {
        var teardowns = 0
        override func teardown() { teardowns += 1 }
    }

    private func makeHandle() throws -> FakeHandle {
        let gates = try XCTUnwrap(HandleGates.make())
        return FakeHandle(gates: gates, queue: DispatchQueue(label: "test.handle"))
    }

    func testCleanCloseIsOkAndIdempotent() throws {
        let handle = try makeHandle()
        XCTAssertEqual(handle.close(), PAError.ok.rawValue)
        XCTAssertEqual(handle.close(), PAError.ok.rawValue)
        XCTAssertEqual(handle.teardowns, 1)
        XCTAssertFalse(handle.eventGate.enter())
        XCTAssertFalse(handle.audioGate.enter())
    }

    func testStuckEventCallbackLeaksAndReportsTimeout() throws {
        let handle = try makeHandle()
        handle.eventTimeoutMs = 50
        let entered = DispatchSemaphore(value: 0)
        let release = DispatchSemaphore(value: 0)
        let gate = handle.eventGate
        Thread {
            guard gate.enter() else { return }
            entered.signal()
            release.wait() // e.g. a handler marshalling synchronously to the thread that closes
            gate.leave()
        }.start()
        entered.wait()
        let leaksBefore = Leaks.count
        XCTAssertEqual(handle.close(), PAError.closeTimeout.rawValue)
        XCTAssertEqual(Leaks.count, leaksBefore + 1)
        let message = pa_last_error()
        XCTAssertNotNil(message)
        pa_free(message)
        release.signal()
        XCTAssertTrue(gate.waitIdle(timeoutMs: 2000))
    }

    func testCloseFromInsideACallbackIsDeferred() throws {
        let handle = try makeHandle()
        XCTAssertTrue(handle.eventGate.enter())
        XCTAssertEqual(handle.close(), PACloseResult.deferred)
        handle.eventGate.leave()
        let deadline = Date().addingTimeInterval(2)
        while handle.teardowns == 0 && Date() < deadline { usleep(1000) }
        XCTAssertEqual(handle.teardowns, 1)
    }
}

/// The C gate: enter/leave/close semantics and the "never after close" guarantee.
final class GateTests: XCTestCase {
    func testEnterFailsAfterClose() throws {
        let gate = try XCTUnwrap(CallbackGate())
        XCTAssertTrue(gate.enter())
        XCTAssertTrue(gate.currentThreadInside)
        gate.leave()
        XCTAssertFalse(gate.currentThreadInside)
        gate.close()
        XCTAssertFalse(gate.enter())
        XCTAssertTrue(gate.isClosed)
        XCTAssertTrue(gate.waitIdle(timeoutMs: 10))
    }

    func testWaitIdleWaitsForInFlightCallback() throws {
        let gate = try XCTUnwrap(CallbackGate())
        let entered = DispatchSemaphore(value: 0)
        let finished = Atomicish()
        DispatchQueue.global().async {
            guard gate.enter() else { return }
            entered.signal()
            usleep(50_000)
            finished.set()
            gate.leave()
        }
        entered.wait()
        gate.close()
        XCTAssertTrue(gate.waitIdle(timeoutMs: 2000))
        XCTAssertTrue(finished.value)
    }

    func testUnboundedWaitReturnsOnceIdle() throws {
        // enter/leave must happen on the same thread (the thread-local re-entrancy stack).
        let gate = try XCTUnwrap(CallbackGate())
        let entered = DispatchSemaphore(value: 0)
        DispatchQueue.global().async {
            guard gate.enter() else { return }
            entered.signal()
            usleep(30_000)
            gate.leave()
        }
        entered.wait()
        gate.close()
        gate.waitIdleForever()
        XCTAssertTrue(gate.waitIdle(timeoutMs: 0))
    }

    func testWaitIdleTimesOut() throws {
        let gate = try XCTUnwrap(CallbackGate())
        XCTAssertTrue(gate.enter())
        gate.close()
        XCTAssertFalse(gate.waitIdle(timeoutMs: 20))
        gate.leave()
        XCTAssertTrue(gate.waitIdle(timeoutMs: 20))
    }

    func testNoCallbackRunsAfterCloseReturns() throws {
        let gate = try XCTUnwrap(CallbackGate())
        let afterClose = Atomicish()
        let closed = Atomicish()
        let group = DispatchGroup()
        for _ in 0..<4 {
            DispatchQueue.global().async(group: group) {
                while true {
                    guard gate.enter() else { return }
                    if closed.value { afterClose.set() }
                    gate.leave()
                }
            }
        }
        usleep(20_000)
        gate.close()
        XCTAssertTrue(gate.waitIdle(timeoutMs: 2000))
        closed.set()
        group.wait()
        XCTAssertFalse(afterClose.value)
    }
}

private final class Atomicish: @unchecked Sendable {
    private let lock = NSLock()
    private var flag = false
    var value: Bool {
        lock.lock()
        defer { lock.unlock() }
        return flag
    }

    func set() {
        lock.lock()
        flag = true
        lock.unlock()
    }
}
