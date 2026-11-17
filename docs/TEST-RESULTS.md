# Verification results

Date: 2026-11-17. Windows x64 engineering host; OS build 29695. PowerShell 7.7.0, Codex CLI 0.169.0, Ungoogled Chromium installation with Chromium product version 157.0.8103.78, Git 2.56.0, GitHub CLI 2.104.0, .NET SDK 10.0.404, Inno Setup 7.1.1.

Real-world COG login and application acceptance: **USER-CONFIRMED SUCCESSFUL**.

Isolated-home authentication: **NOT YET VERIFIED**. This is a separate environment. Its initial `Not logged in` result is not a failed acceptance test of the owner's working COG session.

Evidence provenance: the owner explicitly confirmed personal login and successful use in Mission 03. This is human evidence, not an invented automated end-to-end result. Sanitized authentication and preservation evidence is in [auth-acceptance.json](verification/auth-acceptance.json).

## Automated results

The existing Release build previously completed with zero warnings and zero errors. Mission 03 did not rebuild it. The executable core suite was rerun against the exact packaged core assembly and passed 48 of 48 checks. Four publication-audit regression checks and ten installed GUI/terminal checks also passed again. All 400 installed payload files match the preserved publish payload. Machine-readable, nonsecret evidence is in [verification](verification/).

| Requested verification | Actual result |
|---|---|
| Windows GUI launches | PASS: visible window, responsive process, all five navigation tabs |
| PowerShell 7.7+ detection | PASS: executes version command and selects 7.7.0 |
| Codex detection | PASS: verifies native executable and npm shims by version command |
| Authentication status | PASS: existing ChatGPT session, empty isolated home, API-key fixture, unknown/error/timeout cases |
| Browser selection | PASS: Chromium metadata/path checks, rejected wrong/missing/unconfirmed paths, selected executable launched visibly with separate test profile |
| Real-world COG login and application use | USER-CONFIRMED SUCCESSFUL: explicit owner statement in Mission 03 |
| Separate isolated-home authentication | NOT YET VERIFIED: mandatory fresh-login gate; no inference about the working session |
| Encrypted credential vault | PASS: DPAPI round-trip, metadata encryption, replacement, deletion, tamper rejection, failed-decryption preservation |
| No secrets in logs | PASS: generated secret excluded; log API accepts only event enum values |
| No plaintext credentials in Git | PASS after staged-source publication audit; no user credentials were used in test fixtures |
| No ChatGPT Desktop integration | PASS source review: no integration, private-file read, install, or desktop launch code; test process tree uses PowerShell and Codex CLI |
| Real Codex terminal | PASS: GUI launches real codex.exe via pwsh.exe 7.7, with workspace-write and on-request approvals |
| GitHub CLI integration | PASS: installed Git/gh versions and existing authenticated account recognized; inactive/failed/malformed account fixtures rejected |
| Installer build | PASS: self-contained Windows x64 COG-Setup.exe |
| Installed app launches | PASS: repeated GUI and real terminal test from installed directory |
| Uninstallation preserves credentials | PASS: executable and shortcuts removed; pre-existing Codex auth/configuration hashes unchanged, local COG data retained |

Full-access command construction and explicit UI confirmation are verified; no full-access model task was executed. Synthetic API-key transport is tested against a local receiver, not against a paid API or live account. DPAPI cross-user rejection follows the current-user Windows API contract; a second Windows account was not created for testing.

An inherited-output-pipe regression reproduced a command deadline overrun in the first candidate and passed after the fix. Publication-audit tests prove that clean working files cannot conceal staged synthetic credentials, removed historical synthetic values are still detected, and private credential filenames are rejected. The synthetic fixture repository is never published.

## Release gate

The committed pre-Mission 03 release requirements explicitly require a fresh login in a separate Codex home. That isolated test remains mandatory; the owner's real-world acceptance does not fabricate a result for it. The official device flow is launched with `cli_auth_credentials_store="file"`, and verification uses the identical test home and storage option. Passwords, device codes, tokens and browser cookies are never collected in test reports. The existing COG settings continue to select the original home.

The publication script requires both the human-confirmed acceptance and a successful official CLI status check in the same isolated home, plus preservation, regression and artifact checks. There is no acceptance switch that can bypass missing evidence.

The installer lifecycle report is retained from the earlier successful installation/uninstallation test and bound to the unchanged installer SHA-256. Mission 03 reran the installed GUI and terminal checks; it did not rerun installation/uninstallation over the working installation. Separate reports preserve those dates and scopes.

The installer is unsigned. No claim is made about SmartScreen reputation, every Windows 11 patch level, arbitrary portable installation locations, or future Codex CLI compatibility.
