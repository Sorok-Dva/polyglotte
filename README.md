<p align="right"><b>English</b> · <a href="README.fr.md">Français</a></p>

<div align="center">

<img src="assets/polyglotte.png" alt="Polyglotte logo" width="112" height="112">

# Polyglotte

**Real-time voice translation for Discord, on Windows and macOS.**<br>
Speak your language: your team hears you in theirs, in your own voice.<br>
Teammates' speech comes back to you as subtitles, or dubbed in your headset.

[![CI](https://github.com/Sorok-Dva/polyglotte/actions/workflows/ci.yml/badge.svg)](https://github.com/Sorok-Dva/polyglotte/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/Sorok-Dva/polyglotte?sort=semver)](https://github.com/Sorok-Dva/polyglotte/releases/latest)
[![License: MIT](https://img.shields.io/github/license/Sorok-Dva/polyglotte)](LICENSE)
[![Platforms](https://img.shields.io/badge/platform-Windows%20%7C%20macOS-4c6ef5)](#install)
[![Sponsors](https://img.shields.io/github/sponsors/Sorok-Dva?logo=githubsponsors&label=sponsors)](https://github.com/sponsors/Sorok-Dva)

[Website](https://sorok-dva.github.io/polyglotte/) ·
[Demo video](https://www.youtube.com/watch?v=iwgb7Es6ySU) ·
[Download](https://github.com/Sorok-Dva/polyglotte/releases/latest) ·
[Install](#install) ·
[How it works](#how-it-works) ·
[Cost](#cost) ·
[Limitations](#known-limitations) ·
[Known issues](#known-issues) ·
[Support the project](#support-the-project)

<br>

<img src="docs/images/main-en.png" alt="Polyglotte main window: Translate mode, my voice translated to English, Discord detected" width="400">
&nbsp;&nbsp;
<img src="docs/images/translation.png" alt="Translation window: teammates' Polish, German and English speech translated to French, with the original text and detected language" width="418">

<br><br>

<a href="https://www.youtube.com/watch?v=iwgb7Es6ySU"><img src="docs/images/demo-video.jpg" alt="Watch the Polyglotte demo video on YouTube" width="560"></a>

</div>

## Why

You play in a multilingual guild. The common language is English, or German, or Polish… and you understand it
well enough, but **speaking it is another story**, especially in the middle of a boss fight. And sometimes
teammates switch to a language you do not understand at all.

Polyglotte sits between your microphone and Discord:

- **You speak your language.** Your teammates hear the translation, **in your own voice**, through Discord as usual.
- **They speak theirs.** You read what they said, translated, in a subtitles window next to your game, and you can
  also hear it dubbed in your headset.

No bot, no Discord integration, nothing for your teammates to install. It is powered by Google's
[Gemini Live Translate](https://ai.google.dev/gemini-api/docs/live-api/live-translate) model, a simultaneous
interpreter that streams speech to speech.

## Features

- **Two-way translation.** "My voice" (outgoing) and "Others" (incoming) run as two independent sessions, each with
  its own target language, and can be turned on or off separately.
- **Your own voice.** The model reproduces the voice of whoever is speaking: there is no voice to pick or train.
- **Three modes for your voice**: **Translate**, **Direct** (your real voice, low latency, for when you want to
  speak the language yourself) and **Mute**.
  - **Automatic fallback.** If translation becomes unavailable (connection lost, API error), Polyglotte switches to
    Direct so that you stay reachable, shows why, and switches back when it recovers.
  - **Headset sounds** announce every mode change, manual or automatic, so you always know whether your real voice
    is going out. These sounds never go to Discord.
- **Discord-only capture.** Only Discord's audio is translated, never your game's music or spell effects (Windows
  process loopback, macOS Core Audio process tap).
- **Subtitles window** with the translation, the original text and the detected language; your own sentences appear
  too, in another colour, so you can check what was said for you. Adjustable font size, always on top, copy and
  clear, and a **compact overlay** (borderless, semi-transparent, last lines only).
- **Optional dubbing**: hear your teammates' translated speech in your headset, with its own volume.
- **Original voices slider**: turn your teammates' original Discord voices down so you mostly hear the translation.
  The translation still gets their full voice. Windows lowers Discord in the volume mixer and restores it when
  Polyglotte closes; macOS mutes Discord and replays it in your headset at the chosen volume.
- **Global hotkeys** for Mute and Translate ↔ Direct, configurable.
- **Cost meter**: live session cost and running total.
- **Pay only for speech.** A noise gate (with pre-roll and tail so that words are not cut) sends nothing while
  nobody speaks; idle sessions close by themselves.
- **Guided setup**: a first-run wizard checks your key, finds the virtual cable, lets you pick your microphone and
  headset with live meters, and lets you hear your own translated voice before going live.
- **French and English interface**, switchable at any time.
- **Bring your own Gemini API key.** No account, no server, no telemetry: the app talks to Google directly.

<details>
<summary><b>More screenshots</b></summary>
<br>

| Automatic fallback to Direct | First-run wizard | Settings |
| :---: | :---: | :---: |
| <img src="docs/images/fallback.png" alt="Fallback to Direct mode with the reason shown" width="260"> | <img src="docs/images/wizard.png" alt="Setup wizard, virtual cable step" width="300"> | <img src="docs/images/settings.png" alt="Settings window" width="290"> |

Compact overlay, to lay over your game:

<img src="docs/images/compact.png" alt="Compact subtitles overlay" width="440">

The French interface:

<img src="docs/images/main-fr.png" alt="Main window in French" width="300">

</details>

## How it works

```mermaid
flowchart LR
    subgraph out["My voice"]
        mic([Microphone]) --> gate1[Noise gate] --> gem1{{"Gemini Live Translate<br/>→ teammates' language"}}
        gem1 --> sw["Mode switch<br/>Translate · Direct · Mute"]
        mic -.->|"Direct mode / fallback"| sw
        sw --> cable["Virtual cable<br/>VB-CABLE · BlackHole"] --> dmic([Discord microphone])
    end
    subgraph in["Others"]
        dis([Discord audio only]) --> gate2[Noise gate] --> gem2{{"Gemini Live Translate<br/>→ your language"}}
        gem2 --> subs[Subtitles window]
        gem2 -.->|optional| dub([Dubbed voice in your headset])
    end
```

- Your microphone never goes to Discord directly: Discord listens to a **virtual audio cable**, and Polyglotte
  decides what goes into it (the translation, your real voice in Direct mode, or nothing).
- Incoming translation listens to **Discord only**. Your teammates' original voices still reach you through Discord
  as usual, at the level set by the **Original voices** slider (full volume by default).
- Translation is continuous, like a human simultaneous interpreter: it does not wait for the end of your sentence,
  but it does need a little context (see [limitations](#known-limitations)).

More details for developers: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Install

You need a **Gemini API key** ([see below](#get-a-gemini-api-key)) and a free **virtual audio cable**.

### Windows

Requirements: Windows 11 (x64).

Windows 10: untested; incoming Discord capture relies on per-process loopback (Windows build 20348+), which may be
unavailable — outgoing translation should still work.

1. **Install VB-CABLE** (free) from [vb-audio.com/Cable](https://vb-audio.com/Cable/): extract the "VB-CABLE Driver
   Pack", right-click `VBCABLE_Setup_x64.exe` → *Run as administrator* → *Install Driver*, then restart Windows if
   asked.
   > ⚠️ **The VB-CABLE installer may make the cable your Windows default playback or recording device**, and you
   > then hear nothing. Polyglotte's wizard detects this; to fix it, open Windows Settings → System → Sound and pick
   > your usual headset as output and your real microphone as input.
2. **Download** `Polyglotte-win-x64.zip` from the [latest release](https://github.com/Sorok-Dva/polyglotte/releases/latest)
   and extract it anywhere (for example `Documents\Polyglotte`). There is nothing to install: it is a single
   `Polyglotte.exe`.
3. **Run `Polyglotte.exe`.** The exe is not code-signed, so SmartScreen may say "Windows protected your PC": click
   *More info* → *Run anyway*.
4. **Follow the first-run wizard**: API key, VB-CABLE check, microphone and headset, a short test in your headset.
5. **Set up Discord**: *User Settings → Voice & Video*:
   - **Input Device**: `CABLE Output (VB-Audio Virtual Cable)`
   - **Input Mode**: **Voice Activity** (Polyglotte only sends audio when there is something to say), with
     **"Automatically determine input sensitivity" off** and a **low threshold**
   - **Turn off Noise Suppression (Krisp), Echo Cancellation and Automatic Gain Control**: they can clip the start and
     the end of the translated voice (it is synthetic speech, already clean)
   - **Output Device**: your headset, as usual.

Settings and logs live in `%APPDATA%\Polyglotte`. To uninstall, delete the folder (and that one).

### macOS

Requirements: macOS 14.2 or later, Apple Silicon.

1. **Install BlackHole 2ch** (free, open source):
   ```sh
   brew install blackhole-2ch
   ```
   or download it from [existential.audio/blackhole](https://existential.audio/blackhole/). **Restart your Mac**
   afterwards, so that "BlackHole 2ch" appears among the audio devices.
2. **Download** `Polyglotte-macos-arm64.zip` from the [latest release](https://github.com/Sorok-Dva/polyglotte/releases/latest),
   unzip it and move `Polyglotte.app` to your Applications folder.
3. **First launch (Gatekeeper).** The app is signed ad hoc, not notarized by Apple, so macOS blocks it at first:
   - open it once, then go to **System Settings → Privacy & Security** and click **Open Anyway** next to Polyglotte;
   - or, in Terminal:
     ```sh
     xattr -dr com.apple.quarantine /Applications/Polyglotte.app
     ```
4. **Grant the permissions** when macOS asks:
   - **Microphone**, to translate your voice;
   - **Audio capture** (System Settings → Privacy & Security → *Screen & System Audio Recording*, "System Audio
     Recording Only"), to hear Discord.

   If you refused by mistake, enable Polyglotte there again.
5. **Follow the first-run wizard**, then **set up Discord**: *Settings → Voice & Video → Input Device* =
   **BlackHole 2ch**, *Input Mode* = **Voice Activity** with "Automatically determine input sensitivity" **off** and a
   **low threshold**, output = your headset. For best results, also **turn off Noise Suppression (Krisp), Echo
   Cancellation and Automatic Gain Control**: they can clip the start and the end of the translated voice.

> Because the build is signed ad hoc, macOS may ask for the permissions again after an update. If a permission seems
> stuck, remove Polyglotte from the list in Privacy & Security and add it again.

Settings live in `~/Library/Application Support/Polyglotte`, logs in `~/Library/Logs/Polyglotte`, and the API key
in your login Keychain.

### Interface language

The interface opens in French. Switch to English at any time with the **FR | EN** toggle in the title bar of the
main window or the wizard.

## Get a Gemini API key

1. Go to [Google AI Studio → API keys](https://aistudio.google.com/apikey) and sign in with a Google account.
2. Create a key, copy it and paste it in Polyglotte's wizard, which tests it right away.
3. Optional: enable billing on the key's Google Cloud project to use the paid tier (see [Cost](#cost)).

The key is stored encrypted (Windows DPAPI) or in your Keychain (macOS). You can replace it later in the settings.

## Hotkeys

They are global (they also work while your game has focus) and can be changed in the settings (⚙).

| Action | Windows | macOS |
| --- | --- | --- |
| Mute ↔ back to the previous mode (your emergency "mic off") | <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>M</kbd> | <kbd>Ctrl</kbd>+<kbd>Option</kbd>+<kbd>M</kbd> |
| Translate ↔ Direct | <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>D</kbd> | <kbd>Ctrl</kbd>+<kbd>Option</kbd>+<kbd>D</kbd> |

Every switch plays its own short sound in your headset.

## Cost

Polyglotte is free; the Gemini API is billed by Google to your key.

- **Paid tier**: about **$0.037 per minute of speech** per direction ($0.0053/min of audio sent + $0.0315/min of
  audio received), i.e. about $2.20 for a full hour of non-stop talking.
- **Almost nothing is billed during silence**: the noise gate sends nothing while nobody speaks, and usage stops
  being counted (measured). The one exception is the **speech tail**: after each utterance Polyglotte keeps streaming
  **2 seconds of digital silence**, because the model holds back the last words until it receives audio after them
  (without it, "ok, that works" would lose "works" until you speak again). That adds about
  2 s × $0.037/min ≈ **$0.0012 per utterance**, per direction.
- Example: an evening where you speak 20 minutes and your teammates' speech adds up to 40 minutes costs roughly
  60 × $0.037 ≈ **$2.20**.
- **Free tier**: Google offers a free tier with rate limits, but **Google may use what you send to improve its
  products**. Tick "Free tier" in the settings so that the meter shows $0.
- The cost meter shows the current session and a running total, computed from the usage the API reports.
- Incoming translation is billed for its audio output even if you only read the subtitles: Gemini always returns
  translated speech.

Prices are those published by Google at the time of writing and may change: check
[Google's pricing page](https://aistudio.google.com/docs/pricing).

## Known limitations

- **Delay.** Translation starts about **1 to 2.5 seconds** after you start speaking (longer sentences take longer).
  This is inherent to simultaneous interpretation: the model needs a bit of meaning before it can translate.
  For urgent callouts ("stack!", "run!"), use **Direct** (<kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>D</kbd>).
- **Preview model.** `gemini-3.5-live-translate-preview` is a preview: its behaviour, quality, limits and pricing
  may change.
- **Voice cloning can drift**: after a long silence the voice may sound different, the gender may be wrong, and when
  several people speak in quick succession the model may stick to one voice.
- **No speaker identification** for incoming speech: Discord gives a single mixed stream, so subtitles do not say who
  spoke.
- **Unsigned builds**: SmartScreen (Windows) and Gatekeeper (macOS) warn on first launch.
- macOS: Apple Silicon only.

## Known issues

- **Interpretation delay** of about 1 to 2.5 s (see [above](#known-limitations)): use Direct for urgent callouts.
- After a **network fault**, a few seconds of speech can be lost before the automatic switch to Direct.
- **Microphones** whose Windows shared-mode format is neither 16-bit PCM nor 32-bit float are not supported (rare).
- Any device whose name contains "CABLE" or "VB-Audio" is never offered as microphone or headset.
- A partially displayed subtitle line can remain after changing settings (cosmetic).
- Invalid hotkey gestures are ignored without feedback.
- macOS: changing a device's sample rate in Audio MIDI Setup while Polyglotte runs may require a restart.
- macOS: revoking the audio-capture permission while Polyglotte runs may not update the Discord status until a
  restart.
- macOS: after switching keyboard layout, restart Polyglotte for the hotkeys to follow it.
- The command-line self-test (`--selftest`) and the log files are in French.
- **Subtitles only still costs output audio**: Gemini always returns translated speech, even when dubbing is off.
- *Tip (untested suggestion):* if the translated voice sounds clipped in Discord, try disabling Discord's noise
  suppression for the virtual-cable input.

## Privacy and consent

- **Your audio goes to Google.** While someone speaks, the audio (yours and Discord's) is streamed to the Gemini API
  and processed under [Google's terms](https://ai.google.dev/gemini-api/terms). On the free tier, Google may use it
  to improve its products.
- **Tell your teammates.** They hear a machine translation reproducing your voice, and their voices are sent to
  Google and possibly reproduced in your headset. Let your guild or team know you are using voice translation.
- **Your API key** is encrypted with DPAPI (Windows, your user account) or stored in your login Keychain (macOS),
  sent only in a request header, and never written to logs.
- **Nothing is recorded.** No audio and no transcript is ever written to disk; the subtitles disappear when you close
  the app. Logs contain neither audio nor key.
- No telemetry, no analytics, no server of ours: Polyglotte only talks to Google's Gemini API.

## Build from source

### Windows

Requirements: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
git clone https://github.com/Sorok-Dva/polyglotte.git
cd polyglotte
dotnet build Polyglotte.sln
dotnet test Polyglotte.sln
dotnet run --project src/Polyglotte.App
./scripts/publish-win.ps1    # dist/Polyglotte-win-x64.zip
```

### macOS

Requirements: Apple Silicon, macOS 14.2+, Xcode 16 or later (Swift 6), .NET 8 SDK.

```sh
git clone https://github.com/Sorok-Dva/polyglotte.git
cd polyglotte
./scripts/build-mac.sh --test   # native Swift library + .NET solution + tests
./scripts/publish-mac.sh        # dist/Polyglotte.app and dist/Polyglotte-macos-arm64.zip (ad-hoc signed)
```

`Polyglotte --selftest` checks the audio side (devices, sounds, microphone, Discord capture) without calling the API.

## Roadmap

Ideas, not promises:

- Speaker labels for incoming subtitles, if the audio allows it.
- More interface languages (and following the system language by default).
- Linux support (needs a per-application capture equivalent for PipeWire).
- Signed and notarized builds.

Suggestions are welcome in the [issues](https://github.com/Sorok-Dva/polyglotte/issues).

## Contributing

Bug reports, tests on other setups, translations and pull requests are very welcome. Please read
[CONTRIBUTING.md](CONTRIBUTING.md) first (development setup, tests, commit convention and the safety rules every
change must keep), and the [Code of Conduct](CODE_OF_CONDUCT.md). Security issues: see [SECURITY.md](SECURITY.md).

Questions, ideas or just want to chat with other players? Join the **[Discord community](https://discord.gg/5DsgkEPMwW)**.

<p>
<a href="https://discord.gg/5DsgkEPMwW"><img src="https://img.shields.io/badge/Join%20the%20Discord-5865F2?style=for-the-badge&logo=discord&logoColor=white" alt="Join the Discord"></a>
</p>

## Support the project

Polyglotte is free and open source, published by **Sorokdva Labs**, a small independent software studio.
If it helps you and your team understand each other, you can support its development. Donations pay for development
time, test hardware (headsets, a Mac, Windows machines) and the Gemini API costs of testing.

<p>
<a href="https://github.com/sponsors/Sorok-Dva"><img src="https://img.shields.io/badge/Sponsor%20on%20GitHub-ea4aaa?style=for-the-badge&logo=githubsponsors&logoColor=white" alt="Sponsor on GitHub"></a>
<a href="https://buymeacoffee.com/sorokdva"><img src="https://img.shields.io/badge/Buy%20me%20a%20coffee-FFDD00?style=for-the-badge&logo=buymeacoffee&logoColor=black" alt="Buy me a coffee"></a>
<a href="https://www.paypal.biz/sorokdvalabs"><img src="https://img.shields.io/badge/PayPal-00457C?style=for-the-badge&logo=paypal&logoColor=white" alt="Donate with PayPal"></a>
</p>

No pressure: a ⭐ on the repository, a bug report or a word to a friend who games across languages helps a lot too.
Thank you!

The first time you open Polyglotte, an "About" window shows these links (and it stays available under the ⓘ button):

<img src="docs/images/credits-en.png" alt="About window: credits, project links, contribute, Discord and donation buttons" width="400">

## Disclaimer

Polyglotte is an independent project. It is **not affiliated with, endorsed by or sponsored by Discord Inc. or
Google LLC**. Discord is a trademark of Discord Inc.; Gemini and Google are trademarks of Google LLC. VB-CABLE is a
product of VB-Audio Software; BlackHole is a product of Existential Audio Inc. All trademarks belong to their
respective owners.

## License

Released under the [MIT License](LICENSE). Published by Sorokdva Labs.
