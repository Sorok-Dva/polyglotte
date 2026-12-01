## What does this change?

<!-- A short description, and the issue it closes (e.g. "Closes #12"). -->

## How was it tested?

<!-- OS and version, devices (mic, headset, virtual cable), Discord, and what you checked by ear. -->

## Checklist

- [ ] Builds with no warnings; `dotnet test Polyglotte.sln` passes (offline).
- [ ] `native/macos` touched? `swift test` and `./scripts/check-abi.sh` pass.
- [ ] New behaviour is covered by tests.
- [ ] New visible texts exist in French **and** English.
- [ ] Safety invariants still hold: no raw voice on the cable in Translate mode, no sounds on the cable, nothing sent
      during silence, API key never logged (see [CONTRIBUTING.md](https://github.com/Sorok-Dva/polyglotte/blob/main/CONTRIBUTING.md#safety-invariants-do-not-break)).
- [ ] `CHANGELOG.md` updated under `## [Unreleased]` for user-visible changes.
- [ ] Commit messages follow the gitmoji convention (English).
