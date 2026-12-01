// swift-tools-version:6.0
// libPolyglotteAudioMac.dylib: Core Audio, process tap, Keychain and Carbon hotkeys behind a C ABI
// (see include/polyglotte_audio.h). Consumed by Polyglotte.Platform.Mac through P/Invoke.
import PackageDescription

let package = Package(
    name: "PolyglotteAudioMac",
    platforms: [.macOS("14.2")], // Core Audio process taps (CATapDescription) need 14.2.
    products: [
        .library(name: "PolyglotteAudioMac", type: .dynamic, targets: ["PolyglotteAudioMac"]),
        .executable(name: "pa-probe", targets: ["pa-probe"]),
    ],
    targets: [
        // Tiny C helpers: lock-free callback gate (stdatomic), thread-local last error, libproc wrappers.
        .target(name: "CPolyglotteSupport"),
        // Pure Swift logic, no Core Audio: JSON shapes, status codes, handle registry, bundle matching.
        .target(name: "PolyglotteAudioCore"),
        // Core Audio / Security / Carbon implementation and the @_cdecl exports.
        .target(
            name: "PolyglotteAudioMac",
            dependencies: ["PolyglotteAudioCore", "CPolyglotteSupport"],
            linkerSettings: [
                .linkedFramework("CoreAudio"),
                .linkedFramework("AudioToolbox"),
                .linkedFramework("AVFoundation"),
                .linkedFramework("Security"),
                .linkedFramework("Carbon"),
                // Only the pa_* C ABI is public: keep the internal pgl_* C helpers out of the exports.
                .unsafeFlags(["-Xlinker", "-unexported_symbol", "-Xlinker", "_pgl_*"]),
            ]
        ),
        // Harmless diagnostics: device list, tap dry run, permission status (never opens audio).
        .executableTarget(name: "pa-probe", dependencies: ["PolyglotteAudioMac", "PolyglotteAudioCore"]),
        .testTarget(
            name: "PolyglotteAudioMacTests",
            dependencies: ["PolyglotteAudioCore", "PolyglotteAudioMac", "CPolyglotteSupport"]
        ),
    ]
)
