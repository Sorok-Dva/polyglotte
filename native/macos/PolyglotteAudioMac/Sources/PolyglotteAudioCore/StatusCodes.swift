/// Error codes written to `int32_t* err` by the open functions (mirrors PA_ERR_* in polyglotte_audio.h).
public enum PAError: Int32, Sendable, CaseIterable {
    case ok = 0
    case invalidArgument = -1
    case deviceNotFound = -2
    case audioUnit = -3
    case unsupportedFormat = -4
    case permissionDenied = -5
    case internalError = -6
    /// A close / unregister timed out waiting for a client callback: the native object is leaked
    /// on purpose and the callback's ctx must stay valid forever.
    case closeTimeout = -7
}

/// Return value of the close-like functions besides PA_OK / PA_ERR_CLOSE_TIMEOUT.
public enum PACloseResult {
    /// Called from one of the handle's own callbacks: teardown finishes on a background thread.
    public static let deferred: Int32 = 1
}

/// Status written by `pa_tap_open_bundle_prefix` (mirrors PA_TAP_* in polyglotte_audio.h).
public enum PATapStatus: Int32, Sendable, CaseIterable {
    case ok = 0
    case noProcess = 1
    case permissionDenied = 2
    case unsupportedOS = 3
    case error = 4

    /// A handle is returned for OK (attached) and NO_PROCESS (waiting for the process); NULL otherwise.
    public var returnsHandle: Bool { self == .ok || self == .noProcess }
}

/// Options of `pa_tap_open_bundle_prefix_ex` (mirrors PA_TAP_OPTION_* in polyglotte_audio.h).
public struct TapOptions: Sendable, Equatable {
    /// PA_TAP_OPTION_MUTE: the tapped processes are muted while the tap exists.
    public static let muteFlag: UInt32 = 0x1
    /// Every flag this ABI version knows; any other bit is rejected.
    public static let knownFlags: UInt32 = muteFlag

    /// The user no longer hears the tapped processes (CATapDescription.muteBehavior = .muted).
    public var muted: Bool

    public init(muted: Bool = false) {
        self.muted = muted
    }

    /// nil when `raw` holds a bit this ABI version does not know.
    public static func parse(_ raw: UInt32) -> TapOptions? {
        guard raw & ~knownFlags == 0 else { return nil }
        return TapOptions(muted: raw & muteFlag != 0)
    }
}

/// Asynchronous events delivered to `pa_event_cb` (mirrors PA_EVENT_* in polyglotte_audio.h).
public enum PAEvent: Int32, Sendable, CaseIterable {
    case deviceLost = 1
    case tapAttached = 2
    case tapDetached = 3
    case error = 4
    /// Tap: audio capture permission is (now) denied; the tap is detached until it is granted.
    case permissionDenied = 5
}

/// Permission state (mirrors PA_PERMISSION_* in polyglotte_audio.h).
public enum PAPermission: Int32, Sendable, CaseIterable {
    case unknown = 0
    case denied = 1
    case authorized = 2

    /// AVAuthorizationStatus raw values: 0 notDetermined, 1 restricted, 2 denied, 3 authorized.
    public static func fromAVAuthorizationStatus(_ raw: Int) -> PAPermission {
        switch raw {
        case 3: return .authorized
        case 1, 2: return .denied
        default: return .unknown
        }
    }

    /// TCCAccessPreflight result: 0 granted, 1 denied, anything else unknown / not determined.
    public static func fromTCCPreflight(_ raw: Int) -> PAPermission {
        switch raw {
        case 0: return .authorized
        case 1: return .denied
        default: return .unknown
        }
    }
}

public struct OSVersion: Sendable, Equatable, Comparable {
    public var major: Int
    public var minor: Int
    public var patch: Int

    public init(_ major: Int, _ minor: Int, _ patch: Int = 0) {
        self.major = major
        self.minor = minor
        self.patch = patch
    }

    public static func < (a: OSVersion, b: OSVersion) -> Bool {
        (a.major, a.minor, a.patch) < (b.major, b.minor, b.patch)
    }

    /// Core Audio process taps appeared in macOS 14.2.
    public static let processTapMinimum = OSVersion(14, 2, 0)
}

public enum TapStatusMapping {
    /// Status before any Core Audio object is created (OS, permission, matching processes).
    public static func preflight(os: OSVersion, permission: PAPermission, matchingProcesses: Int) -> PATapStatus {
        if os < OSVersion.processTapMinimum { return .unsupportedOS }
        // "unknown" is fine: macOS shows its prompt when the tap starts.
        if permission == .denied { return .permissionDenied }
        return matchingProcesses > 0 ? .ok : .noProcess
    }

    /// Status after trying to create the tap / aggregate device / IOProc (nil = not attempted).
    /// A failure counts as PERMISSION_DENIED when the OSStatus is a permission error or when the
    /// permission reads as denied right after the failure.
    public static func afterCreate(
        preflight: PATapStatus, createStatus: Int32?, isPermissionError: Bool = false, permissionAfterFailure: PAPermission = .unknown
    ) -> PATapStatus {
        guard preflight == .ok, let createStatus else { return preflight }
        if createStatus == 0 { return .ok }
        return isPermissionError || permissionAfterFailure == .denied ? .permissionDenied : .error
    }

    /// While the permission is not known to be granted, a running tap re-reads it on every poll:
    /// macOS prompts when the tap starts, and a "deny" leaves the tap running but silent.
    public static func shouldRecheckPermission(_ permission: PAPermission) -> Bool {
        permission != .authorized
    }

    /// What a running tap does after re-reading the permission.
    public enum PermissionTransition: Equatable, Sendable {
        case none
        /// Destroy the tap, post PA_EVENT_PERMISSION_DENIED once, stay detached.
        case revoke
        /// No longer denied: attach again on this evaluation.
        case restore
    }

    public static func permissionTransition(from old: PAPermission, to new: PAPermission) -> PermissionTransition {
        if new == .denied && old != .denied { return .revoke }
        if old == .denied && new != .denied { return .restore }
        return .none
    }
}
