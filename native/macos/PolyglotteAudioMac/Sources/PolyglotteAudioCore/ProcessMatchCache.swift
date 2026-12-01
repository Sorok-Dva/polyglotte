/// Per audio process object verdicts, so the tap's 3 s poll only evaluates new objects.
/// Not thread-safe: owned by one serial queue.
public final class ProcessMatchCache {
    public struct Verdict: Sendable {
        public var matched: Bool
        public var cacheable: Bool

        public init(matched: Bool, cacheable: Bool) {
            self.matched = matched
            self.cacheable = cacheable
        }
    }

    private var verdicts: [UInt32: Bool] = [:]

    public init() {}

    public var cachedCount: Int { verdicts.count }

    /// Sorted matching object IDs. Vanished objects are forgotten; `evaluate` runs for objects
    /// never seen before and for those whose previous verdict was not cacheable.
    public func matchingIDs(objects: [UInt32], evaluate: (UInt32) -> Verdict) -> [UInt32] {
        let present = Set(objects.filter { $0 != 0 })
        verdicts = verdicts.filter { present.contains($0.key) }
        var result: [UInt32] = []
        for object in present {
            let matched: Bool
            if let cached = verdicts[object] {
                matched = cached
            } else {
                let verdict = evaluate(object)
                matched = verdict.matched
                if verdict.cacheable { verdicts[object] = verdict.matched }
            }
            if matched { result.append(object) }
        }
        return result.sorted()
    }
}
