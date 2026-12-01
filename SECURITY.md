# Security Policy

## Supported versions

Only the latest release of Polyglotte receives security fixes.

| Version | Supported |
| --- | --- |
| 0.1.x (latest) | Yes |
| Older | No |

## Reporting a vulnerability

**Please do not open a public issue for security problems.**

<!-- If private vulnerability reporting is disabled on the repository, contact the maintainer through their GitHub profile instead: https://github.com/Sorok-Dva -->
Report them privately through GitHub's private vulnerability reporting:
[Security › Report a vulnerability](https://github.com/Sorok-Dva/polyglotte/security/advisories/new).

Please include:

- the affected version and OS (Windows or macOS, version);
- what an attacker could do, and the steps to reproduce;
- any logs or proof of concept (never include a real API key).

We aim to acknowledge reports within 7 days and to agree on a fix and disclosure timeline with you. Polyglotte is
maintained by a small team (Sorokdva Labs) on a best-effort basis, so please be patient.

## Scope

Examples of what we consider security issues:

- the Gemini API key leaking (logs, files, crash reports, URLs, other processes);
- audio or transcripts written to disk, or sent anywhere other than the Gemini Live API;
- your raw voice reaching Discord in Translate mode, or app sounds reaching the virtual cable, without being
  announced;
- code execution or privilege escalation through Polyglotte, its packages or its settings file.

Out of scope: Google's handling of the data you send to Gemini (see Google's terms), Discord itself, and the
virtual audio drivers (VB-CABLE, BlackHole).

## How your API key is protected

- Windows: encrypted with DPAPI (current user scope) and stored in `%APPDATA%\Polyglotte\settings.json`.
- macOS: stored in your login Keychain (service `com.sorokdva.polyglotte`).
- It is sent only in the `x-goog-api-key` HTTP header over TLS, and is never written to logs.
