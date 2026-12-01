import PolyglotteAudioCore
@testable import PolyglotteAudioMac
import XCTest

final class MatchCacheTests: XCTestCase {
    func testCacheableVerdictsAreEvaluatedOnce() {
        let cache = ProcessMatchCache()
        var evaluated: [UInt32] = []
        let evaluate: (UInt32) -> ProcessMatchCache.Verdict = { object in
            evaluated.append(object)
            return ProcessMatchCache.Verdict(matched: object % 2 == 0, cacheable: true)
        }
        XCTAssertEqual(cache.matchingIDs(objects: [3, 2, 4, 1], evaluate: evaluate), [2, 4])
        XCTAssertEqual(evaluated.sorted(), [1, 2, 3, 4])
        evaluated = []
        // Unchanged process list: no work at all.
        XCTAssertEqual(cache.matchingIDs(objects: [1, 2, 3, 4], evaluate: evaluate), [2, 4])
        XCTAssertEqual(evaluated, [])
        // A new object is evaluated, a vanished one is forgotten.
        XCTAssertEqual(cache.matchingIDs(objects: [1, 2, 6], evaluate: evaluate), [2, 6])
        XCTAssertEqual(evaluated, [6])
        XCTAssertEqual(cache.cachedCount, 3)
    }

    func testNonCacheableVerdictsAreReevaluated() {
        let cache = ProcessMatchCache()
        var calls = 0
        let evaluate: (UInt32) -> ProcessMatchCache.Verdict = { _ in
            calls += 1
            return ProcessMatchCache.Verdict(matched: calls > 1, cacheable: false)
        }
        XCTAssertEqual(cache.matchingIDs(objects: [7], evaluate: evaluate), [])
        XCTAssertEqual(cache.matchingIDs(objects: [7], evaluate: evaluate), [7]) // bundle ID appeared later
        XCTAssertEqual(calls, 2)
        XCTAssertEqual(cache.matchingIDs(objects: [0, 0], evaluate: evaluate), []) // kAudioObjectUnknown ignored
    }

    func testLazyMatchSkipsPathLookupsWhenTheBundleIDDecides() {
        var lookups = 0
        let enclosing: () -> [String] = { lookups += 1; return ["com.hnc.Discord"] }
        let ancestors: () -> [String] = { lookups += 1; return ["com.hnc.Discord"] }
        let hit = BundlePrefixMatcher.lazyMatch(bundleID: "com.hnc.Discord.helper", prefix: "com.hnc.Discord", enclosingBundleIDs: enclosing, ancestorBundleIDs: ancestors)
        XCTAssertEqual(hit.reason, .bundleID)
        XCTAssertTrue(hit.cacheable)
        let miss = BundlePrefixMatcher.lazyMatch(bundleID: "com.apple.Safari", prefix: "com.hnc.Discord", enclosingBundleIDs: enclosing, ancestorBundleIDs: ancestors)
        XCTAssertNil(miss.reason)
        XCTAssertTrue(miss.cacheable)
        XCTAssertEqual(lookups, 0)
    }

    func testLazyMatchFallsBackForProcessesWithoutBundleID() {
        let viaApp = BundlePrefixMatcher.lazyMatch(bundleID: "", prefix: "com.hnc.Discord", enclosingBundleIDs: { ["com.hnc.Discord"] }, ancestorBundleIDs: { [] })
        XCTAssertEqual(viaApp.reason, .enclosingApp)
        XCTAssertFalse(viaApp.cacheable)
        let viaParent = BundlePrefixMatcher.lazyMatch(bundleID: nil, prefix: "com.hnc.Discord", enclosingBundleIDs: { [] }, ancestorBundleIDs: { ["com.hnc.DiscordPTB"] })
        XCTAssertEqual(viaParent.reason, .ancestor)
        let none = BundlePrefixMatcher.lazyMatch(bundleID: nil, prefix: "com.hnc.Discord", enclosingBundleIDs: { [] }, ancestorBundleIDs: { [] })
        XCTAssertNil(none.reason)
    }

    func testHertzFormattingNeverTraps() {
        XCTAssertEqual(DeviceLossWatcher.hertz(48_000), "48000")
        XCTAssertEqual(DeviceLossWatcher.hertz(44_099.6), "44100")
        XCTAssertEqual(DeviceLossWatcher.hertz(.nan), "?")
        XCTAssertEqual(DeviceLossWatcher.hertz(.infinity), "?")
        XCTAssertEqual(DeviceLossWatcher.hertz(-.infinity), "?")
        XCTAssertEqual(DeviceLossWatcher.hertz(0), "?")
        XCTAssertEqual(DeviceLossWatcher.hertz(1e300), "?")
    }
}
