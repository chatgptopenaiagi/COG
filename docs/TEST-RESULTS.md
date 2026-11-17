# Verification results

Date: 2026-11-17. Windows x64 engineering host; OS build 29695. PowerShell 7.7.0, Codex CLI 0.169.0, Ungoogled Chromium installation with Chromium product version 157.0.8103.78, Git 2.56.0, GitHub CLI 2.104.0, .NET SDK 10.0.404, Inno Setup 7.1.1.

Interactive login acceptance: PENDING

## Automated results

The final Release build completed with zero warnings and zero errors. The executable core suite passed 48 of 48 checks. Four publication-audit regression checks also passed. Machine-readable, nonsecret evidence is in [verification](verification/).

| Requested verification | Actual result |
|---|---|
| Windows GUI launches | PASS: visible window, responsive process, all five navigation tabs |
| PowerShell 7.7+ detection | PASS: executes version command and selects 7.7.0 |
| Codex detection | PASS: verifies native executable and npm shims by version command |
| Authentication status | PASS: existing ChatGPT session, empty isolated home, API-key fixture, unknown/error/timeout cases |
| Browser selection | PASS: Chromium metadata/path checks, rejected wrong/missing/unconfirmed paths, selected executable launched visibly with separate test profile |
| Interactive browser authentication | PARTIAL: official CLI commands and browser routing verified; complete new-account sign-in requires human acceptance |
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

The new ChatGPT login test remains pending. The test cannot be completed by collecting a password, importing cookies, or automating account authorization. Follow the [manual acceptance procedure](BUILD.md). Public repository creation and release publication remain pending until this gate is satisfied. The publication script refuses to run without recorded acceptance and validates the installer hash against the installation test.

The installer is unsigned. No claim is made about SmartScreen reputation, every Windows 11 patch level, arbitrary portable installation locations, or future Codex CLI compatibility.
