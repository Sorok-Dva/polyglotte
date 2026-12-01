import Foundation

/// An audio process object (kAudioHardwarePropertyProcessObjectList) and what we know about it.
public struct AudioProcessCandidate: Sendable, Equatable, Codable {
    public var objectID: UInt32
    public var pid: Int32
    /// kAudioProcessPropertyBundleID (may be empty for helpers / CLI tools).
    public var bundleID: String?
    public var executablePath: String?
    /// Bundle IDs of the .app bundles enclosing the executable, innermost first.
    public var enclosingBundleIDs: [String]
    /// Bundle IDs (own or enclosing app) of the parent process chain, nearest first.
    public var ancestorBundleIDs: [String]
    public var isRunningOutput: Bool?

    public init(
        objectID: UInt32, pid: Int32, bundleID: String?, executablePath: String? = nil,
        enclosingBundleIDs: [String] = [], ancestorBundleIDs: [String] = [], isRunningOutput: Bool? = nil
    ) {
        self.objectID = objectID
        self.pid = pid
        self.bundleID = bundleID
        self.executablePath = executablePath
        self.enclosingBundleIDs = enclosingBundleIDs
        self.ancestorBundleIDs = ancestorBundleIDs
        self.isRunningOutput = isRunningOutput
    }
}

public enum MatchReason: String, Sendable, Codable {
    case bundleID
    case enclosingApp
    case ancestor
}

/// Dry-run report entry (`pa_tap_dry_run_json`).
public struct TapDryRunEntry: Codable, Sendable, Equatable {
    public var process: AudioProcessCandidate
    public var matched: Bool
    public var reason: MatchReason?
}

public struct TapDryRunReport: Codable, Sendable, Equatable {
    public var prefix: String
    public var permission: String
    public var matchedObjectIDs: [UInt32]
    public var processes: [TapDryRunEntry]
}

public enum BundlePrefixMatcher {
    /// Trimmed prefix, or nil when empty (an empty prefix would match everything).
    public static func normalize(_ prefix: String?) -> String? {
        guard let prefix else { return nil }
        let trimmed = prefix.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? nil : trimmed
    }

    /// Case-insensitive prefix test ("com.hnc.Discord" matches ".helper", PTB, Canary…).
    public static func hasPrefix(_ bundleID: String?, _ prefix: String) -> Bool {
        guard let bundleID, !bundleID.isEmpty else { return false }
        return bundleID.lowercased().hasPrefix(prefix.lowercased())
    }

    public static func match(_ candidate: AudioProcessCandidate, prefix: String) -> MatchReason? {
        if hasPrefix(candidate.bundleID, prefix) { return .bundleID }
        if candidate.enclosingBundleIDs.contains(where: { hasPrefix($0, prefix) }) { return .enclosingApp }
        if candidate.ancestorBundleIDs.contains(where: { hasPrefix($0, prefix) }) { return .ancestor }
        return nil
    }

    /// Cheap matching for the tap's poll: the bundle ID decides alone when present; only processes
    /// without one pay for the path / parent-chain lookups. `cacheable` is false for the latter
    /// (their bundle ID may still be filled in later).
    public static func lazyMatch(
        bundleID: String?, prefix: String, enclosingBundleIDs: () -> [String], ancestorBundleIDs: () -> [String]
    ) -> (reason: MatchReason?, cacheable: Bool) {
        if let bundleID, !bundleID.isEmpty {
            return (hasPrefix(bundleID, prefix) ? .bundleID : nil, true)
        }
        if enclosingBundleIDs().contains(where: { hasPrefix($0, prefix) }) { return (.enclosingApp, false) }
        if ancestorBundleIDs().contains(where: { hasPrefix($0, prefix) }) { return (.ancestor, false) }
        return (nil, false)
    }

    /// Sorted, de-duplicated object IDs of the matching processes (never our own PID).
    public static func matchingObjectIDs(_ candidates: [AudioProcessCandidate], prefix: String, excludingPID: Int32) -> [UInt32] {
        let ids = candidates
            .filter { $0.pid != excludingPID && $0.objectID != 0 && match($0, prefix: prefix) != nil }
            .map(\.objectID)
        return Array(Set(ids)).sorted()
    }

    public static func dryRun(_ candidates: [AudioProcessCandidate], prefix: String, excludingPID: Int32, permission: PAPermission) -> TapDryRunReport {
        let entries = candidates.map { candidate -> TapDryRunEntry in
            let reason = candidate.pid == excludingPID ? nil : match(candidate, prefix: prefix)
            return TapDryRunEntry(process: candidate, matched: reason != nil, reason: reason)
        }
        let permissionName: String
        switch permission {
        case .authorized: permissionName = "authorized"
        case .denied: permissionName = "denied"
        case .unknown: permissionName = "unknown"
        }
        return TapDryRunReport(
            prefix: prefix,
            permission: permissionName,
            matchedObjectIDs: matchingObjectIDs(candidates, prefix: prefix, excludingPID: excludingPID),
            processes: entries
        )
    }

    /// Paths of the .app bundles containing an executable, innermost first.
    /// "/A/Discord.app/Contents/Frameworks/Discord Helper.app/Contents/MacOS/Discord Helper"
    /// → ["/A/Discord.app/Contents/Frameworks/Discord Helper.app", "/A/Discord.app"].
    public static func enclosingAppPaths(_ executablePath: String?) -> [String] {
        guard let executablePath, executablePath.hasPrefix("/") else { return [] }
        let components = executablePath.split(separator: "/", omittingEmptySubsequences: true)
        var result: [String] = []
        var current = ""
        for component in components {
            current += "/" + component
            if component.lowercased().hasSuffix(".app") { result.append(current) }
        }
        return result.reversed()
    }
}
