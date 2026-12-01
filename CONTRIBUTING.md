# Contributing to Polyglotte

Thanks for your interest! Bug reports, testing on other hardware, translations and pull requests are all welcome.

Before you start, please read the [Code of Conduct](CODE_OF_CONDUCT.md) and skim
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Ways to help

- **Report a bug** with the [bug report form](https://github.com/Sorok-Dva/polyglotte/issues/new?template=bug_report.yml).
  Logs help a lot (they contain neither audio nor your API key):
  Windows `%APPDATA%\Polyglotte\logs`, macOS `~/Library/Logs/Polyglotte`.
- **Suggest a feature** with the [feature request form](https://github.com/Sorok-Dva/polyglotte/issues/new?template=feature_request.yml).
- **Test** on hardware or setups we have not tried (other headsets, other Discord builds, Windows 10, …).
- **Security issues**: do not open a public issue, see [SECURITY.md](SECURITY.md).

For anything bigger than a small fix, please open an issue first so we can agree on the approach.

## Development setup

### Windows

- Windows 11 x64 and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
- [VB-CABLE](https://vb-audio.com/Cable/) to run the app for real (not needed for building or testing).

```powershell
dotnet build Polyglotte.sln
dotnet test Polyglotte.sln
dotnet run --project src/Polyglotte.App
```

Package: `./scripts/publish-win.ps1` (creates `dist/Polyglotte-win-x64.zip`).

Developing from WSL with the Windows SDK: `scripts/dn` runs the Windows `dotnet.exe` with path conversion
(`scripts/dn build Polyglotte.sln`, `scripts/dn test Polyglotte.sln`), and `scripts/publish-win` runs the
PowerShell packaging script.

### macOS

- macOS 14.2 or later on Apple Silicon, Xcode 16 or later (Swift 6), and the .NET 8 SDK.
- [BlackHole 2ch](https://existential.audio/blackhole/) to run the app for real (`brew install blackhole-2ch`, then
  reboot).

```sh
./scripts/build-mac.sh --test      # Swift library (release) + .NET solution + tests
./scripts/publish-mac.sh           # dist/Polyglotte.app and dist/Polyglotte-macos-arm64.zip (ad-hoc signed)
```

The native library alone:

```sh
cd native/macos/PolyglotteAudioMac
swift build -c release && swift test && ./scripts/check-abi.sh
```

Run the app from the `.app` bundle rather than `dotnet run`: macOS attributes the microphone and audio capture
permissions to the bundle (otherwise to your terminal).

## Tests

- All automated tests are **offline**: no audio device, no network, no API key. Keep it that way; use the fakes in
  `tests/Polyglotte.Core.Tests/Fakes` (WebSocket transport, live session) and a fake `TimeProvider`.
- New logic goes into `Polyglotte.Core` (or another testable class) with unit tests. Bug fixes come with a test that
  fails before the fix.
- The build treats warnings as errors.
- Every visible text goes through localization (`src/Polyglotte.App/Localization/Strings.*.axaml`) **in both
  French and English**. Completeness tests fail if a key is missing in one language.
- End-to-end audio behaviour is checked by hand: `--selftest` (devices, sounds, microphone, Discord capture,
  without calling the API) and a real call.

## Safety invariants (do not break)

These are promises made to users. A pull request that weakens one of them will not be merged:

1. **In Translate mode, your raw voice never reaches the virtual cable.** Falling back to Direct is always announced
   by a sound and on screen.
2. **Notification sounds (and dubbed audio) never go to the virtual cable**, nor to an aggregate device that contains
   it or whose content is unknown.
3. **Nothing is sent to Gemini during silence.** The noise gate must stay in front of every lane, and idle sessions
   close.
4. **The API key is never logged**, never stored in clear text and never put in a URL (header only).
5. No audio and no transcript is written to disk.

## Commit messages

English, [gitmoji](https://gitmoji.dev/) + conventional type and scope:

```
<emoji> <type>(<scope>): <message>
```

Examples: `✨ feat(ui): add a compact overlay`, `🐛 fix(core): …`, `♻️ refactor(macos): …`, `✅ test(core): …`,
`📝 docs: …`, `💄 style(ui): …`, `👷 ci: …`, `📦 build(win): …`, `🔒 fix(security): …`.

Code comments in the existing code base are in French; you may write new ones in English or French.

## Pull request checklist

- [ ] The solution builds with no warnings, and all tests pass (`dotnet test Polyglotte.sln`).
- [ ] If you touched `native/macos`: `swift test` and `./scripts/check-abi.sh` pass.
- [ ] New behaviour is covered by tests (offline).
- [ ] New visible texts exist in French and English.
- [ ] The safety invariants above still hold.
- [ ] `CHANGELOG.md` has an entry under `## [Unreleased]` for user-visible changes.
- [ ] The description says how you tested it (OS, devices, Discord), especially for audio changes.

## Releases (maintainers)

1. Move the `Unreleased` entries of `CHANGELOG.md` to a new version section and update `<Version>` in
   `Directory.Build.props`.
2. Optional dry run: run the **Release** workflow by hand from the Actions tab. It builds and smoke-tests both
   packages and uploads them as workflow artifacts, without creating a release.
3. Tag `vX.Y.Z` and push the tag. The release workflow builds both packages and publishes the GitHub Release with
   the changelog section as notes.

By contributing, you agree that your contributions are licensed under the [MIT License](LICENSE).
