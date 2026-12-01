# Changelog

All notable changes to Polyglotte are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.2.0] - 2026-12-01

### Added

- **"Original voices" slider** in the "Others" card, next to the dubbed-voice slider (both now show a percentage).
  It turns teammates' original Discord voices down, live, while the translation keeps receiving their full voice.
  - Windows: Discord's sessions are lowered in the Windows volume mixer (never the game, never the master volume)
    and restored when the slider goes back to 100 %, when the incoming lane is turned off and when Polyglotte
    closes. After a crash, Discord's volume is restored, output by output, at the next start or as soon as Discord
    shows up. The capture is compensated so the translation keeps the original level; for that reason Discord goes
    no lower than 5 %, and the compensation backs off by itself if it makes the capture clip.
  - macOS: below 100 %, Polyglotte replays Discord in the headset at the chosen volume and the process tap mutes
    Discord only while that replay plays; if the replay fails, Discord is unmuted within a second (native library
    ABI 4: `pa_tap_open_bundle_prefix_ex` with `PA_TAP_OPTION_MUTE`).
  - `--selftest --discord-volume` (Windows) lowers Discord to 25 % for a few seconds, restores it, and prints its
    sessions and captured levels.

## [0.1.0] - 2026-12-01

First public release, for Windows 11 (x64) and macOS 14.2 or later (Apple Silicon).

### Added

- **Two-way real-time voice translation for Discord** with Gemini Live Translate
  (`gemini-3.5-live-translate-preview`), one independent session per direction.
- **Outgoing ("My voice")**: your microphone is translated into the target language and played, in your own voice,
  into a virtual cable that Discord uses as its microphone (VB-CABLE on Windows, BlackHole 2ch on macOS).
- **Incoming ("Others")**: only Discord's audio is captured (Windows process loopback on the Discord process tree,
  Core Audio process tap on macOS), so game sounds and music are never sent. Teammates' speech is shown as
  subtitles in the translation window, with the original text and detected language, and can optionally be dubbed
  into your headset.
- **Three voice modes**: Translate, Direct (your raw voice, low-latency passthrough) and Mute.
  - Automatic fallback to Direct when translation is unavailable (connection lost, API error), with a clear
    on-screen reason, and an automatic return to Translate when it recovers.
  - A distinct sound in your headset for every mode change, manual or automatic. Sounds never go to Discord.
- **Global hotkeys**: Ctrl+Alt+M (mute toggle) and Ctrl+Alt+D (Translate ↔ Direct) on Windows,
  Ctrl+Option+M and Ctrl+Option+D on macOS. Both are configurable.
- **Translation window** with adjustable font size, "always on top", copy and clear, and a **compact overlay mode**
  (borderless, semi-transparent, last lines only).
- **First-run wizard**: Gemini API key with a connection test, virtual cable detection (with a warning when the cable
  became a Windows default device), microphone and headset choice with live meters, a "speak and hear yourself"
  trial in your headset, and the Discord setup reminder.
- **Settings**: target languages (13), devices, noise gate thresholds with live meters, idle timeout, glossary of
  names to keep as is, hotkeys, free tier switch.
- **Cost meter**: live session cost and persisted running total, from the usage reported by the API.
- **Noise gate with pre-roll and tail** on both directions: nothing is sent to Gemini during silence, so silence is
  never billed. Idle sessions close after a configurable delay and reopen on the next speech.
- **Robustness**: automatic reconnection with session resumption, seamless hand-over before the server's ~10-minute
  session limit, bounded playback buffers (no delay build-up), device hot-plug handling, Discord restart detection.
- **French and English user interface**, switchable at any time.
- **Packages**: a single self-contained `Polyglotte.exe` for Windows, and an ad-hoc signed `Polyglotte.app` for macOS.
- `--version` and `--selftest` command-line options (the self-test checks devices, sounds, microphone and Discord
  capture without calling the API).
- **Function keys alone as hotkeys**: F1–F24 can be bound without a modifier (handy for F13–F24 macro keys). On macOS,
  F21–F24 are rejected (no native key code).


- **"About" window** shown once at first launch (and any time via the new ⓘ button in the header): credits, project
  links, how to contribute, the Discord community and donation shortcuts (GitHub Sponsors, Buy Me a Coffee, PayPal).
  Only a fixed list of https project links can be opened.
- **"My language"** setting (wizard and settings, default French): the "My voice" badge shows the pair ("FR → EN"),
  the others' target language follows it by default, and an amber warning appears when your voice would be
  "translated" into your own language. When the two targets are swapped (my voice → my language, the others → another), a one-click
  "Fix: FR → EN / → FR" button puts them back.
- Discord tips (README, wizard): Voice Activity without automatic sensitivity, and Noise Suppression (Krisp), Echo
  Cancellation and Automatic Gain Control off, so the translated voice is not clipped.

### Fixed during pre-release testing

- **No more alarming "unexpected error in the background" dialog** when a setting is toggled while a connection is
  being opened: abandoned connection tasks are now always observed, and stray background exceptions are only logged.
- **The end of a sentence is no longer held back until you speak again**, and very short phrases ("ok, that works",
  "yes") are translated at all: after each utterance Polyglotte streams 2 s of digital silence (the "speech tail",
  both directions), because the streaming interpreter keeps the last words until it receives audio after them.
  Measured with the new `tools/LatencyBench`; costs about $0.0012 per utterance and direction. The "last sentence
  sent" line also stays open during the tail.
- The **"To" picker** only lists the virtual cable (VB-CABLE / BlackHole); a headset saved there by mistake is ignored
  with a warning, and a missing cable is shown in place of the list.
- **Default headset**: without a saved choice, Polyglotte now takes the Windows default *communications* device, then
  the default device (never the cable), instead of the first default it found.
- Scrolling over a closed list (main window, settings, wizard) no longer changes a target language or a device:
  the page scrolls instead.

### Security

- The Gemini API key is stored encrypted with DPAPI (Windows, current user) or in the login Keychain (macOS). It is
  sent only in the `x-goog-api-key` header, never in a URL, and is never written to logs.
- No audio and no transcript is ever written to disk. Logs contain neither audio nor key.
- In Translate mode your raw voice never reaches the virtual cable; notification sounds never reach it in any mode.

### Known issues

- Translation starts 1 to 2.5 seconds after you begin speaking. This is inherent to simultaneous interpretation by
  the model; use Direct mode for urgent callouts.
- The Gemini model is a preview: its behaviour, quality and pricing may change.
- Voice cloning can drift (after long silences, or when several people speak in quick succession).
- Incoming translation cannot tell speakers apart: Discord provides a single mixed stream.
- After a network fault, a few seconds of speech can be lost before the automatic switch to Direct.
- Microphones whose Windows shared-mode format is neither 16-bit PCM nor 32-bit float are not supported (rare).
- Any device whose name contains "CABLE" or "VB-Audio" is never offered as microphone or headset.
- A partially displayed subtitle line can remain after changing settings (cosmetic).
- Invalid hotkey gestures are ignored without feedback.
- macOS: changing a device's sample rate in Audio MIDI Setup while the app runs may require a restart.
- macOS: revoking the audio-capture permission while the app runs may not update the Discord status until restart.
- macOS: after switching keyboard layout, restart the app for the hotkeys to follow it.
- The command-line self-test and the log files are in French.
- Subtitles only still incurs output-audio cost: Gemini always returns translated speech.
- Windows 10 is untested: incoming Discord capture relies on per-process loopback (Windows build 20348+), which may
  be unavailable there; outgoing translation should still work.
- Tip (untested suggestion): if the translated voice sounds clipped, try disabling Discord's noise suppression on
  the virtual-cable input.
- The builds are not code-signed by a trusted authority: Windows SmartScreen and macOS Gatekeeper warn on first
  launch. On macOS, permissions may be asked again after an update.
- macOS builds are Apple Silicon only (arm64).

[Unreleased]: https://github.com/Sorok-Dva/polyglotte/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/Sorok-Dva/polyglotte/releases/tag/v0.1.0
