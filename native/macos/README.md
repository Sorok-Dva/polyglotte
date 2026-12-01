# libPolyglotteAudioMac

Native macOS services for Polyglotte, as a Swift dynamic library with a C ABI. `Polyglotte.Platform.Mac` loads it through P/Invoke.

- Lists Core Audio devices and reports changes.
- Captures the microphone and plays to a chosen output device (AUHAL).
- Captures only Discord's audio through a Core Audio process tap. The tap covers every process whose bundle ID starts with `com.hnc.Discord`, helpers included. With `PA_TAP_OPTION_MUTE` (`pa_tap_open_bundle_prefix_ex`) the tap also mutes Discord, so the app can replay it at a lower volume.
- Stores the API key in the Keychain.
- Registers global hotkeys with Carbon `RegisterEventHotKey`.

The ABI is documented in [`PolyglotteAudioMac/include/polyglotte_audio.h`](PolyglotteAudioMac/include/polyglotte_audio.h): every function, which thread each callback runs on, and who owns what.

## Requirements

- macOS 14.2 or later (process taps), Apple Silicon.
- Xcode with Swift 6.

## Build and test

```sh
cd native/macos/PolyglotteAudioMac
swift build -c release      # .build/release/libPolyglotteAudioMac.dylib (install name @rpath/…)
swift test                  # pure logic + C ABI error paths; opens no audio device
./scripts/check-abi.sh      # exported pa_* symbols == header, then a C program linked to the dylib
```

`PA_TEST_KEYCHAIN=1 swift test` also runs a keychain round trip. Run it only from a logged-in GUI session, because macOS may show a keychain prompt.

## Probe (harmless, safe over ssh)

```sh
.build/release/pa-probe                              # device list (pa_devices_json)
.build/release/pa-probe --tap-dry-run com.hnc.Discord # which audio processes a tap would capture
.build/release/pa-probe --permissions                # microphone / audio-capture status, no prompt
.build/release/pa-probe --listener-selftest 200      # Core Audio listeners really get removed
```

The probe never opens the microphone, starts a tap or plays audio.

## Package layout

| Target | Role |
| --- | --- |
| `CPolyglotteSupport` (C) | Lock-free callback gate (stdatomic), thread-local last error, libproc wrappers. The `pgl_*` symbols are not exported from the dylib. |
| `PolyglotteAudioCore` | Pure Swift, no Core Audio, unit-tested: device JSON, status codes, handle registry, bundle-prefix matching. |
| `PolyglotteAudioMac` | Core Audio, Security and Carbon code, plus the `@_cdecl` exports. Built as the dynamic library product. |
| `pa-probe` | Diagnostic command-line tool. |

## Guarantees

- No Swift trap crosses the C boundary. The code avoids force unwraps, validates every argument and reports errors through return codes and `pa_last_error`.
- Handles are never-reused integers held in a typed registry. Closing a handle twice, closing a stale handle or closing a handle of the wrong kind does nothing.
- Once a `*_close` call returns `PA_OK`, its callbacks are never called again. Every callback runs inside a gate: close shuts the gate, stops Core Audio and waits for callbacks still running.
  - Audio callbacks: close waits without limit, because Core Audio has already stopped the device.
  - Event, device-change and hotkey callbacks: close waits 3 s at most. On timeout the native object is leaked on purpose and close returns `PA_ERR_CLOSE_TIMEOUT`. The caller must then keep its ctx alive forever.
- A handle can be closed from inside its own callback. Close then returns `PA_CLOSE_DEFERRED` and teardown finishes on a background thread.
- Callbacks must never block on, or synchronously marshal to, a thread that may call close. Close must never be called while holding a lock a callback needs. See "Close contract" in the header.
- Property listeners use the function-pointer API (`AudioObjectAddPropertyListener` with a refcon). The block API did not remove listeners when called from Swift: `pa-probe --listener-selftest` measured notifications still arriving after removal.

## The host app's job

- `Info.plist` must contain `NSMicrophoneUsageDescription` and `NSAudioCaptureUsageDescription`.
- The hotkeys need a running main event loop (Avalonia provides one).
- Keychain items go to the login keychain, not the data-protection keychain. The data-protection keychain needs an entitlement that an ad hoc signed app cannot have. After an update, macOS may ask once more to allow access to the item.

## Diagnostics

`PA_TAP_WITH_OUTPUT_CLOCK=1` clocks the tap's aggregate device on the system output device (the layout of Apple's sample code). Without it, the aggregate device contains only the tap. Use this switch only if the tap-only aggregate delivers nothing.
