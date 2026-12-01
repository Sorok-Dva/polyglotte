import Foundation
import PolyglotteAudioCore
import XCTest

private struct FakeDeviceSource: AudioDeviceSource {
    var list: [RawAudioDevice]
    var defaultIn: UInt32?
    var defaultOut: UInt32?
    func devices() -> [RawAudioDevice] { list }
    func defaultInputID() -> UInt32? { defaultIn }
    func defaultOutputID() -> UInt32? { defaultOut }
}

private final class FakeClosable: PAClosable {
    var closeCount = 0
    var result: Int32 = 0
    func close() -> Int32 {
        closeCount += 1
        return result
    }
}

private final class OtherClosable: PAClosable {
    func close() -> Int32 { 0 }
}

final class DeviceListTests: XCTestCase {
    private let source = FakeDeviceSource(
        list: [
            RawAudioDevice(id: 10, uid: "BuiltInMicrophoneDevice", name: "MacBook Pro Microphone", inputChannels: 1, outputChannels: 0, sampleRate: 48_000),
            RawAudioDevice(id: 11, uid: "BuiltInSpeakerDevice", name: "MacBook Pro Speakers", inputChannels: 0, outputChannels: 2, sampleRate: 48_000),
            RawAudioDevice(id: 12, uid: "BlackHole2ch_UID", name: "BlackHole 2ch", inputChannels: 2, outputChannels: 2, sampleRate: 44_100),
            RawAudioDevice(id: 13, uid: "com.sorokdva.polyglotte.tap.1234", name: "Polyglotte tap", inputChannels: 2, outputChannels: 0, sampleRate: 48_000),
            RawAudioDevice(id: 14, uid: "", name: "No UID", inputChannels: 2, outputChannels: 2, sampleRate: 48_000),
            RawAudioDevice(id: 15, uid: "Silent", name: "No channels", inputChannels: 0, outputChannels: 0, sampleRate: 48_000),
            RawAudioDevice(id: 16, uid: "Weird", name: "", inputChannels: 1, outputChannels: 0, sampleRate: .nan),
        ],
        defaultIn: 10,
        defaultOut: 11
    )

    private func parse(_ json: String) throws -> [[String: Any]] {
        let object = try JSONSerialization.jsonObject(with: Data(json.utf8))
        return try XCTUnwrap(object as? [[String: Any]])
    }

    func testJsonHasExactKeysAndTypes() throws {
        let items = try parse(DeviceList.json(from: source))
        XCTAssertEqual(items.count, 4)
        for item in items {
            XCTAssertEqual(Set(item.keys), DeviceList.jsonKeys)
            XCTAssertTrue(item["uid"] is String)
            XCTAssertTrue(item["name"] is String)
            XCTAssertTrue(item["sampleRate"] is NSNumber)
            XCTAssertTrue(item["channels"] is NSNumber)
            XCTAssertTrue(item["transportType"] is String)
            XCTAssertTrue(item["subDeviceUids"] is [String])
            for key in ["isInput", "isOutput", "isDefaultInput", "isDefaultOutput"] {
                let value = try XCTUnwrap(item[key] as? NSNumber)
                XCTAssertTrue(CFGetTypeID(value) == CFBooleanGetTypeID(), "\(key) must be a JSON boolean")
            }
        }
    }

    func testFlagsAndDefaults() throws {
        let entries = DeviceList.entries(from: source)
        XCTAssertEqual(entries.map(\.uid), ["BuiltInMicrophoneDevice", "BuiltInSpeakerDevice", "BlackHole2ch_UID", "Weird"])
        let mic = entries[0]
        XCTAssertTrue(mic.isInput && !mic.isOutput && mic.isDefaultInput && !mic.isDefaultOutput)
        XCTAssertEqual(mic.channels, 1)
        let speakers = entries[1]
        XCTAssertTrue(!speakers.isInput && speakers.isOutput && speakers.isDefaultOutput)
        let blackHole = entries[2]
        XCTAssertTrue(blackHole.isInput && blackHole.isOutput && !blackHole.isDefaultInput && !blackHole.isDefaultOutput)
        XCTAssertEqual(blackHole.sampleRate, 44_100)
        XCTAssertEqual(blackHole.inputChannels, 2)
        XCTAssertEqual(blackHole.outputChannels, 2)
        let weird = entries[3]
        XCTAssertEqual(weird.name, "Weird") // empty name falls back to the UID
        XCTAssertEqual(weird.sampleRate, 0) // NaN never reaches the JSON encoder
    }

    func testTransportTypeNames() {
        XCTAssertEqual(TransportType.fourCC("bltn"), 0x626C_746E) // kAudioDeviceTransportTypeBuiltIn
        XCTAssertEqual(TransportType.name(TransportType.fourCC("bltn")), "builtin")
        XCTAssertEqual(TransportType.name(TransportType.fourCC("usb ")), "usb")
        XCTAssertEqual(TransportType.name(TransportType.fourCC("blue")), "bluetooth")
        XCTAssertEqual(TransportType.name(TransportType.fourCC("blea")), "bluetooth")
        XCTAssertEqual(TransportType.name(TransportType.fourCC("virt")), "virtual")
        XCTAssertEqual(TransportType.name(TransportType.fourCC("grup")), "aggregate")
        XCTAssertEqual(TransportType.name(TransportType.fourCC("fgrp")), "aggregate")
        XCTAssertEqual(TransportType.name(TransportType.fourCC("hdmi")), "unknown")
        XCTAssertEqual(TransportType.name(0), "unknown")
    }

    func testMultiOutputDeviceListsItsSubDevices() throws {
        let fake = FakeDeviceSource(
            list: [
                RawAudioDevice(id: 1, uid: "BuiltInSpeakerDevice", name: "Speakers", inputChannels: 0, outputChannels: 2,
                               sampleRate: 48_000, transportType: TransportType.fourCC("bltn")),
                RawAudioDevice(id: 2, uid: "BlackHole2ch_UID", name: "BlackHole 2ch", inputChannels: 2, outputChannels: 2,
                               sampleRate: 48_000, transportType: TransportType.fourCC("virt")),
                RawAudioDevice(id: 3, uid: "~:AMS2_StackedOutput:0", name: "Multi-Output Device", inputChannels: 0,
                               outputChannels: 2, sampleRate: 48_000, transportType: TransportType.fourCC("grup"),
                               subDeviceUIDs: ["BuiltInSpeakerDevice", "", "BlackHole2ch_UID", "~:AMS2_StackedOutput:0"]),
            ],
            defaultIn: nil, defaultOut: 3
        )
        let entries = DeviceList.entries(from: fake)
        XCTAssertEqual(entries.map(\.transportType), ["builtin", "virtual", "aggregate"])
        XCTAssertEqual(entries[0].subDeviceUids, [])
        XCTAssertEqual(entries[2].subDeviceUids, ["BuiltInSpeakerDevice", "BlackHole2ch_UID"]) // no empty, never itself
        XCTAssertTrue(entries[2].isDefaultOutput)
        let items = try parse(DeviceList.json(from: fake))
        XCTAssertEqual(items[2]["subDeviceUids"] as? [String], ["BuiltInSpeakerDevice", "BlackHole2ch_UID"])
    }

    func testEmptySourceIsEmptyArray() {
        XCTAssertEqual(DeviceList.json(from: FakeDeviceSource(list: [], defaultIn: nil, defaultOut: nil)), "[]")
    }

    func testUnicodeNamesRoundTrip() throws {
        let fake = FakeDeviceSource(
            list: [RawAudioDevice(id: 1, uid: "u", name: "Casque « Élodie » 🎧", inputChannels: 0, outputChannels: 2, sampleRate: 48_000)],
            defaultIn: nil, defaultOut: nil
        )
        let items = try parse(DeviceList.json(from: fake))
        XCTAssertEqual(items.first?["name"] as? String, "Casque « Élodie » 🎧")
    }
}

final class StatusMappingTests: XCTestCase {
    func testAbiValuesAreStable() {
        XCTAssertEqual(PATapStatus.ok.rawValue, 0)
        XCTAssertEqual(PATapStatus.noProcess.rawValue, 1)
        XCTAssertEqual(PATapStatus.permissionDenied.rawValue, 2)
        XCTAssertEqual(PATapStatus.unsupportedOS.rawValue, 3)
        XCTAssertEqual(PATapStatus.error.rawValue, 4)
        XCTAssertEqual(PAError.ok.rawValue, 0)
        XCTAssertEqual(PAError.invalidArgument.rawValue, -1)
        XCTAssertEqual(PAError.deviceNotFound.rawValue, -2)
        XCTAssertEqual(PAError.audioUnit.rawValue, -3)
        XCTAssertEqual(PAError.unsupportedFormat.rawValue, -4)
        XCTAssertEqual(PAError.permissionDenied.rawValue, -5)
        XCTAssertEqual(PAError.internalError.rawValue, -6)
        XCTAssertEqual(PAError.closeTimeout.rawValue, -7)
        XCTAssertEqual(PACloseResult.deferred, 1)
        XCTAssertEqual(PAEvent.permissionDenied.rawValue, 5)
        XCTAssertEqual(PAEvent.deviceLost.rawValue, 1)
        XCTAssertEqual(PAEvent.tapAttached.rawValue, 2)
        XCTAssertEqual(PAEvent.tapDetached.rawValue, 3)
        XCTAssertEqual(PAEvent.error.rawValue, 4)
    }

    func testPreflight() {
        let sonoma = OSVersion(14, 2)
        XCTAssertEqual(TapStatusMapping.preflight(os: OSVersion(14, 1, 9), permission: .authorized, matchingProcesses: 3), .unsupportedOS)
        XCTAssertEqual(TapStatusMapping.preflight(os: OSVersion(13, 6), permission: .denied, matchingProcesses: 0), .unsupportedOS)
        XCTAssertEqual(TapStatusMapping.preflight(os: sonoma, permission: .denied, matchingProcesses: 3), .permissionDenied)
        XCTAssertEqual(TapStatusMapping.preflight(os: sonoma, permission: .denied, matchingProcesses: 0), .permissionDenied)
        XCTAssertEqual(TapStatusMapping.preflight(os: OSVersion(27, 0, 1), permission: .unknown, matchingProcesses: 0), .noProcess)
        XCTAssertEqual(TapStatusMapping.preflight(os: OSVersion(27, 0, 1), permission: .unknown, matchingProcesses: 2), .ok)
        XCTAssertEqual(TapStatusMapping.preflight(os: OSVersion(15, 0), permission: .authorized, matchingProcesses: 1), .ok)
    }

    func testAfterCreate() {
        XCTAssertEqual(TapStatusMapping.afterCreate(preflight: .ok, createStatus: 0), .ok)
        XCTAssertEqual(TapStatusMapping.afterCreate(preflight: .ok, createStatus: -3), .error)
        XCTAssertEqual(TapStatusMapping.afterCreate(preflight: .noProcess, createStatus: nil), .noProcess)
        XCTAssertEqual(TapStatusMapping.afterCreate(preflight: .permissionDenied, createStatus: nil), .permissionDenied)
        XCTAssertEqual(TapStatusMapping.afterCreate(preflight: .ok, createStatus: 0x2168_6F67, isPermissionError: true), .permissionDenied)
        XCTAssertEqual(TapStatusMapping.afterCreate(preflight: .ok, createStatus: -3, permissionAfterFailure: .denied), .permissionDenied)
        XCTAssertEqual(TapStatusMapping.afterCreate(preflight: .ok, createStatus: -3, permissionAfterFailure: .unknown), .error)
        XCTAssertEqual(TapStatusMapping.afterCreate(preflight: .ok, createStatus: 0, permissionAfterFailure: .denied), .ok)
        XCTAssertTrue(PATapStatus.ok.returnsHandle)
        XCTAssertTrue(PATapStatus.noProcess.returnsHandle)
        XCTAssertFalse(PATapStatus.permissionDenied.returnsHandle)
        XCTAssertFalse(PATapStatus.unsupportedOS.returnsHandle)
        XCTAssertFalse(PATapStatus.error.returnsHandle)
    }

    func testRunningTapPermissionFollowUp() {
        XCTAssertTrue(TapStatusMapping.shouldRecheckPermission(.unknown))
        XCTAssertTrue(TapStatusMapping.shouldRecheckPermission(.denied))
        XCTAssertFalse(TapStatusMapping.shouldRecheckPermission(.authorized))
        // Prompt answered "deny" while the tap runs: detach and report once.
        XCTAssertEqual(TapStatusMapping.permissionTransition(from: .unknown, to: .denied), .revoke)
        XCTAssertEqual(TapStatusMapping.permissionTransition(from: .authorized, to: .denied), .revoke)
        XCTAssertEqual(TapStatusMapping.permissionTransition(from: .denied, to: .denied), .none)
        XCTAssertEqual(TapStatusMapping.permissionTransition(from: .denied, to: .authorized), .restore)
        XCTAssertEqual(TapStatusMapping.permissionTransition(from: .denied, to: .unknown), .restore)
        XCTAssertEqual(TapStatusMapping.permissionTransition(from: .unknown, to: .authorized), .none)
        XCTAssertEqual(TapStatusMapping.permissionTransition(from: .unknown, to: .unknown), .none)
    }

    func testPermissionMappings() {
        XCTAssertEqual(PAPermission.fromAVAuthorizationStatus(0), .unknown)
        XCTAssertEqual(PAPermission.fromAVAuthorizationStatus(1), .denied)
        XCTAssertEqual(PAPermission.fromAVAuthorizationStatus(2), .denied)
        XCTAssertEqual(PAPermission.fromAVAuthorizationStatus(3), .authorized)
        XCTAssertEqual(PAPermission.fromTCCPreflight(0), .authorized)
        XCTAssertEqual(PAPermission.fromTCCPreflight(1), .denied)
        XCTAssertEqual(PAPermission.fromTCCPreflight(2), .unknown)
        XCTAssertEqual(PAPermission.fromTCCPreflight(-1), .unknown)
    }
}

final class TapOptionsTests: XCTestCase {
    func testFlagValueMatchesTheHeader() {
        XCTAssertEqual(TapOptions.muteFlag, 0x1) // PA_TAP_OPTION_MUTE
        XCTAssertEqual(TapOptions.knownFlags, 0x1)
    }

    func testParse() {
        XCTAssertEqual(TapOptions.parse(0), TapOptions(muted: false))
        XCTAssertEqual(TapOptions.parse(0x1), TapOptions(muted: true))
        XCTAssertNil(TapOptions.parse(0x2))
        XCTAssertNil(TapOptions.parse(0x3))
        XCTAssertNil(TapOptions.parse(UInt32.max))
    }

    func testDefaultIsUnmuted() {
        XCTAssertFalse(TapOptions().muted)
    }
}

final class HandleRegistryTests: XCTestCase {
    func testCloseIsIdempotent() {
        let registry = HandleRegistry()
        let fake = FakeClosable()
        let id = registry.insert(fake)
        XCTAssertNotEqual(id, 0)
        XCTAssertEqual(registry.close(id, as: FakeClosable.self), 0)
        XCTAssertNil(registry.close(id, as: FakeClosable.self))
        XCTAssertNil(registry.close(id, as: FakeClosable.self))
        XCTAssertEqual(fake.closeCount, 1)
        XCTAssertEqual(registry.count, 0)
    }

    func testHandlesAreNeverReused() {
        let registry = HandleRegistry()
        let first = registry.insert(FakeClosable())
        registry.close(first, as: FakeClosable.self)
        let second = registry.insert(FakeClosable())
        XCTAssertNotEqual(first, second)
        XCTAssertNil(registry.lookup(first, as: FakeClosable.self))
        XCTAssertNotNil(registry.lookup(second, as: FakeClosable.self))
    }

    func testWrongKindIsANoOp() {
        let registry = HandleRegistry()
        let fake = FakeClosable()
        let id = registry.insert(fake)
        XCTAssertNil(registry.close(id, as: OtherClosable.self))
        XCTAssertEqual(fake.closeCount, 0)
        XCTAssertEqual(registry.count, 1)
        XCTAssertEqual(registry.close(id, as: FakeClosable.self), 0)
        XCTAssertEqual(fake.closeCount, 1)
    }

    func testCloseResultIsPropagated() {
        let registry = HandleRegistry()
        let fake = FakeClosable()
        fake.result = PAError.closeTimeout.rawValue
        let id = registry.insert(fake)
        XCTAssertEqual(registry.close(id, as: FakeClosable.self), -7)
        XCTAssertNil(registry.close(id, as: FakeClosable.self)) // still idempotent
    }

    func testUnknownAndNullHandles() {
        let registry = HandleRegistry()
        XCTAssertNil(registry.close(0, as: FakeClosable.self))
        XCTAssertNil(registry.close(987_654, as: FakeClosable.self))
        XCTAssertEqual(HandleRegistry.id(for: nil), 0)
        let id = registry.insert(FakeClosable())
        XCTAssertEqual(HandleRegistry.id(for: HandleRegistry.pointer(for: id)), id)
        XCTAssertNil(HandleRegistry.pointer(for: 0))
    }

    func testConcurrentCloseClosesOnce() {
        let registry = HandleRegistry()
        let fakes = (0..<64).map { _ in FakeClosable() }
        let ids = fakes.map { registry.insert($0) }
        DispatchQueue.concurrentPerform(iterations: 512) { index in
            registry.close(ids[index % ids.count], as: FakeClosable.self)
        }
        XCTAssertEqual(fakes.map(\.closeCount), Array(repeating: 1, count: fakes.count))
        XCTAssertEqual(registry.count, 0)
    }
}

final class BundlePrefixMatcherTests: XCTestCase {
    private let prefix = "com.hnc.Discord"

    func testDirectBundleIDs() {
        for id in ["com.hnc.Discord", "com.hnc.Discord.helper", "com.hnc.Discord.helper.Renderer", "com.hnc.DiscordPTB", "COM.HNC.DISCORD.helper"] {
            XCTAssertEqual(BundlePrefixMatcher.match(AudioProcessCandidate(objectID: 1, pid: 2, bundleID: id), prefix: prefix), .bundleID, id)
        }
        for id in ["com.spotify.client", "com.hnc.Discor", "org.com.hnc.Discord", ""] {
            XCTAssertNil(BundlePrefixMatcher.match(AudioProcessCandidate(objectID: 1, pid: 2, bundleID: id), prefix: prefix), id)
        }
        XCTAssertNil(BundlePrefixMatcher.match(AudioProcessCandidate(objectID: 1, pid: 2, bundleID: nil), prefix: prefix))
    }

    func testHelperWithoutBundleIDMatchesThroughEnclosingAppOrParent() {
        let helper = AudioProcessCandidate(objectID: 5, pid: 50, bundleID: "", enclosingBundleIDs: ["com.hnc.Discord.helper", "com.hnc.Discord"])
        XCTAssertEqual(BundlePrefixMatcher.match(helper, prefix: prefix), .enclosingApp)
        let child = AudioProcessCandidate(objectID: 6, pid: 60, bundleID: nil, ancestorBundleIDs: ["com.hnc.Discord"])
        XCTAssertEqual(BundlePrefixMatcher.match(child, prefix: prefix), .ancestor)
        let stranger = AudioProcessCandidate(objectID: 7, pid: 70, bundleID: "com.apple.Music", ancestorBundleIDs: ["com.apple.finder"])
        XCTAssertNil(BundlePrefixMatcher.match(stranger, prefix: prefix))
    }

    func testMatchingObjectIDsAreSortedUniqueAndExcludeSelf() {
        let candidates = [
            AudioProcessCandidate(objectID: 30, pid: 3, bundleID: "com.hnc.Discord.helper"),
            AudioProcessCandidate(objectID: 10, pid: 1, bundleID: "com.hnc.Discord"),
            AudioProcessCandidate(objectID: 10, pid: 1, bundleID: "com.hnc.Discord"),
            AudioProcessCandidate(objectID: 20, pid: 2, bundleID: "com.spotify.client"),
            AudioProcessCandidate(objectID: 40, pid: 99, bundleID: "com.hnc.Discord.fake-self"),
            AudioProcessCandidate(objectID: 0, pid: 4, bundleID: "com.hnc.Discord"),
        ]
        XCTAssertEqual(BundlePrefixMatcher.matchingObjectIDs(candidates, prefix: prefix, excludingPID: 99), [10, 30])
    }

    func testNormalize() {
        XCTAssertNil(BundlePrefixMatcher.normalize(nil))
        XCTAssertNil(BundlePrefixMatcher.normalize("   "))
        XCTAssertEqual(BundlePrefixMatcher.normalize("  com.hnc.Discord\n"), "com.hnc.Discord")
    }

    func testEnclosingAppPaths() {
        XCTAssertEqual(
            BundlePrefixMatcher.enclosingAppPaths("/Applications/Discord.app/Contents/Frameworks/Discord Helper (Renderer).app/Contents/MacOS/Discord Helper (Renderer)"),
            ["/Applications/Discord.app/Contents/Frameworks/Discord Helper (Renderer).app", "/Applications/Discord.app"]
        )
        XCTAssertEqual(BundlePrefixMatcher.enclosingAppPaths("/usr/libexec/coreaudiod"), [])
        XCTAssertEqual(BundlePrefixMatcher.enclosingAppPaths(nil), [])
        XCTAssertEqual(BundlePrefixMatcher.enclosingAppPaths("relative/Foo.app/x"), [])
    }

    func testDryRunReport() throws {
        let candidates = [
            AudioProcessCandidate(objectID: 10, pid: 1, bundleID: "com.hnc.Discord"),
            AudioProcessCandidate(objectID: 20, pid: 2, bundleID: "com.apple.Safari"),
        ]
        let report = BundlePrefixMatcher.dryRun(candidates, prefix: prefix, excludingPID: 0, permission: .unknown)
        XCTAssertEqual(report.matchedObjectIDs, [10])
        XCTAssertEqual(report.processes.map(\.matched), [true, false])
        XCTAssertEqual(report.processes.first?.reason, .bundleID)
        XCTAssertEqual(report.permission, "unknown")
        let decoded = try JSONDecoder().decode(TapDryRunReport.self, from: Data(DeviceList.encode(report).utf8))
        XCTAssertEqual(decoded, report)
    }
}

final class CStringsTests: XCTestCase {
    func testCopyAndRead() throws {
        let pointer = try XCTUnwrap(CStrings.copy("héllo 🎧"))
        defer { free(pointer) }
        XCTAssertEqual(CStrings.read(pointer), "héllo 🎧")
        XCTAssertNil(CStrings.read(nil))
        var invalid: [CChar] = [CChar(bitPattern: 0xFF), CChar(bitPattern: 0xFE), 0]
        XCTAssertNil(invalid.withUnsafeMutableBufferPointer { CStrings.read($0.baseAddress) })
    }
}
