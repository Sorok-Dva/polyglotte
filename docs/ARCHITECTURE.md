# Architecture

This document explains how Polyglotte is put together, for contributors. For what the app does and how to install
it, see the [README](../README.md).

> Code comments and internal log messages are written in French. Public documentation, commit messages and the
> English UI strings are in English.

## Overview

```
My voice (outbound)
  microphone ─► noise gate ─► outbound lane ─► Gemini Live Translate ─► translated voice (24 kHz)
       │                                                                      │
       └─ raw voice ─► "direct" buffer          "translated" buffer ◄─────────┘
                              └──► mode switch: Translate / Direct / Mute ──► virtual cable ──► Discord (microphone)

Others (inbound)
  Discord's audio only ─► noise gate ─► inbound lane ─► Gemini Live Translate ─┬─► subtitles (translation window)
                                                                               └─► dubbed voice ─► headset (optional)

Mode sounds ──► headset only (never the virtual cable)
```

- Two **independent Gemini Live sessions**, one per direction ("lanes"), each with its own target language.
  The outbound lane uses `echoTargetLanguage=true` (if you already speak the target language, you still get through);
  the inbound lane uses `false` (speech already in your language is not repeated).
- Audio to Gemini: 16 kHz mono PCM16 in ~100 ms frames. Audio from Gemini: 24 kHz mono PCM16. The internal bus runs
  at 48 kHz.
- The **noise gate** (threshold, pre-roll ring buffer, hangover) decides what is sent. Nothing is sent during silence,
  so silence is never billed — except the **speech tail** (`SpeechTail`): when speech ends (gate closed, or no frame
  for 300 ms because Discord stopped delivering), 2 s of digital silence are streamed in real time, because the
  streaming interpreter holds the last words until it receives audio after them (measured with `tools/LatencyBench`).
  Speech resuming cancels the tail; tail frames never open a session and are billed like speech.

## Projects

| Project | Target | Role |
| --- | --- | --- |
| `src/Polyglotte.Core` | `net8.0` | Platform-independent logic, fully unit-tested: Gemini Live protocol and session (`Gemini/`), translation lanes (`Lanes/`), voice modes and cues (`Modes/`), audio maths (gate, resampling, chunking, bounded buffers: `Audio/`), cost (`Billing/`), settings (`Config/`), transcripts, hotkey parsing, localization keys, wizard flow. No UI, no OS API. |
| `src/Polyglotte.Platform` | `net8.0` | Interfaces the app needs from the OS: `IPlatformServices`, `IAudioDeviceCatalog`, `IMicCapture`, `IAppAudioCapture`, `IRenderOutput`, `ICuePlayer`, `ISecretStore`, `IGlobalHotkeys`. |
| `src/Polyglotte.Platform.Windows` | `net8.0` (Windows only) | NAudio / WASAPI devices, microphone and render, Discord capture through process loopback (`ActivateAudioInterfaceAsync` with `PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE`), DPAPI key storage, `RegisterHotKey` hotkeys, `--selftest`. |
| `src/Polyglotte.Platform.Mac` | `net8.0` (macOS only) | P/Invoke layer over the native library below: devices, microphone, output, Discord process tap, Keychain, Carbon hotkeys, permissions, `--selftest`. |
| `native/macos/PolyglotteAudioMac` | Swift 6 package | `libPolyglotteAudioMac.dylib`, a Core Audio / Security / Carbon library with a plain C ABI. See its [README](../native/macos/README.md). |
| `src/Polyglotte.App` | `net8.0`, Avalonia 11 | The executable: windows and view models (CommunityToolkit.Mvvm), localization, the `Engine` and its pipelines, platform selection at startup. |
| `tests/Polyglotte.Core.Tests` | xUnit | Unit tests for Core (protocol with a fake WebSocket transport, lanes with a fake time provider, gate, resampling, cost, settings, localization completeness…). |
| `tests/Polyglotte.Platform.Mac.Tests` | xUnit | Pure parts of the macOS layer (capture queue, serial poster, callback context). Run on every OS. |

All tests run offline: no audio device, no network, no API key.

## Engine and pipelines

`Engine` (in the App project) wires everything for one set of settings. A structural settings change (device,
language, gate…) disposes the engine and builds a new one; live settings (UI language, dub volume, font size,
hotkeys) are applied in place.

- **`OutboundPipeline`** ("My voice"): mic → 48 kHz bus → gate → outbound lane. Two bounded playback buffers feed the
  cable: `direct` (raw mic) and `translated` (Gemini audio resampled 24 → 48 kHz). The mode switch picks one buffer
  or silence. **In Translate mode the raw voice is never read.**
- **`InboundPipeline`** ("Others"): Discord capture → gate → inbound lane → transcripts (translation window) and,
  optionally, dubbed audio to the headset.
- **Cue player**: mode change sounds, always to the chosen headset, never to the cable or to an aggregate device that
  might contain it (`DeviceResolver.IsSafeForSounds`).
- **Bounded buffers** (`LatencyCappedWaveProvider`): when a buffer exceeds its cap (0.2 s for the raw voice, 1.5 s for the translation
  and the dub, enough to absorb the bursts Gemini sends), the
  oldest audio is dropped and the drop is logged. Delay never builds up over an evening.

## Translation lanes

`TranslationLane` owns one direction's session lifecycle on a single command loop:

- `Off` → `Idle` (enabled, no session) → `Connecting` on the first speech frame → `Live`.
- After an idle timeout (default 5 min without speech) the session closes; it reopens on the next speech.
- Lost connection → `Reconnecting` with backoff and session resumption (last resumable handle). A refused key →
  `Failed` (no retry until re-enabled).
- **GoAway hand-over**: Gemini sessions last about 10 minutes and the server sends `goAway` ~50 s before the end.
  The lane opens the new session (with the resumption handle) **before** closing the old one, so there is no gap.
- Usage metadata arrives as per-message deltas; they are summed by the cost meter.

The Gemini client (`Gemini/`) is a hand-written WebSocket client for the `BidiGenerateContent` Live API. The key
goes in the `x-goog-api-key` header, never in the URL. Server frames are binary UTF-8 JSON, possibly fragmented.

## Voice modes

`VoiceModeController` decides what reaches Discord:

| Requested mode | Lane healthy | Lane unhealthy |
| --- | --- | --- |
| Translate | translation | **Direct (fallback)** after a short delay, with a warning sound and an on-screen reason |
| Direct | raw voice | raw voice |
| Mute | nothing | nothing |

The fallback has hysteresis (a delay before falling back and a longer one before recovering) so that a flapping
connection does not make the mode oscillate. Each change, manual or automatic, plays its own sound in the headset.
The outbound lane keeps receiving speech during a fallback so that it can recover.

## Threading

- **UI thread** (Avalonia `Dispatcher.UIThread`): windows and view models only. View models poll the engine's state
  properties on a timer; engine events are marshalled with `Dispatcher.Post`, never `Invoke`.
- **Engine start and dispose** open and close devices: always off the UI thread. Window closing is cancellable: the
  window cancels the first close, awaits the engine shutdown, then closes again.
- **Lanes**: each lane serializes its commands on its own loop; WebSocket receive runs on a background task.
- **Audio callbacks** (WASAPI capture threads, Core Audio IO threads): copy samples out and return; no blocking,
  no locks held while calling into the platform's close functions.
- **macOS native callbacks**: never block on, or synchronously marshal to, a thread that may call a close function
  (see the close contract below).

## Platform layer

`PlatformSelector` picks `WindowsPlatformServices` or `MacPlatformServices` at startup; nothing else in the app knows
which OS it runs on, except OS-specific texts (`PlatformTexts`).

| Concern | Windows | macOS |
| --- | --- | --- |
| Virtual cable | VB-CABLE (`CABLE Input` → Discord input `CABLE Output`) | BlackHole 2ch |
| Discord capture | WASAPI process loopback on the `Discord.exe` process tree | Core Audio process tap on every process whose bundle ID starts with `com.hnc.Discord` |
| API key | DPAPI (current user), encrypted blob in `settings.json` | Login Keychain, service `com.sorokdva.polyglotte` |
| Hotkeys | `RegisterHotKey` (Ctrl+Alt+…) | Carbon `RegisterEventHotKey` (Ctrl+Option+…; Cmd is never used by default) |
| Settings | `%APPDATA%\Polyglotte\settings.json` | `~/Library/Application Support/Polyglotte/settings.json` |
| Logs | `%APPDATA%\Polyglotte\logs` | `~/Library/Logs/Polyglotte` |

## Native macOS library (C ABI overview)

`libPolyglotteAudioMac.dylib` is written in Swift and exports plain C symbols (`@_cdecl`), declared in
[`polyglotte_audio.h`](../native/macos/PolyglotteAudioMac/include/polyglotte_audio.h) (ABI version 3, checked at load
time by `PaLibrary`).

- **Functions**: `pa_abi_version`, `pa_last_error`, `pa_free`; devices (`pa_devices_json`,
  `pa_set_devices_changed_callback`); microphone (`pa_mic_permission_status`, `pa_mic_request_permission`,
  `pa_mic_open`, `pa_mic_format`, `pa_mic_close`); output (`pa_out_open`, `pa_out_close`); process tap
  (`pa_tap_permission_status`, `pa_tap_open_bundle_prefix`, `pa_tap_is_attached`, `pa_tap_dry_run_json`,
  `pa_tap_close`); Keychain (`pa_keychain_save`, `pa_keychain_load`, `pa_keychain_delete`); hotkeys
  (`pa_hotkey_register`, `pa_hotkey_unregister`).
- **Data**: audio is float32 interleaved with explicit sample rate and channel count; strings are UTF-8; returned
  strings are freed with `pa_free`; handles are opaque, never-reused integers, and closing an unknown or stale handle
  is a harmless no-op.
- **Errors**: no function throws or aborts; failures are return codes plus `pa_last_error` (thread-local).
- **Close contract**: once a `*_close` returns `PA_OK`, its callbacks will never run again. Closing from inside a
  callback returns `PA_CLOSE_DEFERRED`. An event/hotkey callback stuck for more than 3 s makes close return
  `PA_ERR_CLOSE_TIMEOUT` and leak the native object on purpose (the .NET side then keeps its context alive forever).
- **Threads**: audio callbacks on the Core Audio IO thread; events and device changes on private serial queues;
  hotkeys on the main thread.

The .NET side (`Native/PaNative.cs`, `CallbackContext`, `SerialPoster`, `CaptureQueue`) catches every exception in
`[UnmanagedCallersOnly]` callbacks and hands data to managed threads asynchronously.

## Safety invariants

These are product guarantees. Any change must keep them, with tests where possible:

1. In Translate mode, your raw voice never reaches the virtual cable (also not during reconnection; the fallback to
   Direct is always announced by a sound and on screen).
2. Notification sounds and dubbed audio never go to the virtual cable, nor to an aggregate device that contains it
   or whose content is unknown.
3. Nothing is sent to Gemini during silence (noise gate), except the bounded 2 s speech tail after each utterance,
   and idle sessions are closed.
4. The API key is never logged, never written in clear text, and never put in a URL.
5. No audio and no transcript is written to disk.
6. Every visible text goes through localization, in both French and English (completeness tests enforce it).
