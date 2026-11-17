# COG 2.0.0 Beta | Codex Guardian

COG (Codex Guardian) is a local Windows control center for the official OpenAI Codex CLI. It helps beginners open a project and sign in, and gives developers inspectable diagnostics and authorized recovery actions.

## Download

[Public repository](https://github.com/chatgptopenaiagi/COG) · [Beta release](https://github.com/chatgptopenaiagi/COG/releases/tag/v2.0.0) · [Windows installer](https://github.com/chatgptopenaiagi/COG/releases/download/v2.0.0/COG-Setup-2.0.0-win-x64.exe)

**BETA SOFTWARE: Some issues remain under investigation.** The owner authorized this substantially tested prerelease with an explicitly disclosed, unresolved Chromium profile hash mismatch. The failed comparison remains recorded; see the engineering report and release notes.

Windows 11 x64. The installer includes the .NET 10 runtime, desktop and Start menu shortcuts, icon, version metadata and uninstaller. PowerShell 7.7+, official Codex CLI and Ungoogled Chromium must already be installed; Git and GitHub CLI enable GitHub features. The installer is unsigned. No SmartScreen approval or independent security certification is claimed.

## What is included

- Beginner Mode: six readable readiness indicators and Open Codex, Login with ChatGPT, Check My Computer and Fix a Problem.
- Expert Mode: selected tools and versions, active Codex home, credential-store setting, runtime information, environment-variable presence, project folder and exact terminal command preview. Full access is separately selected and confirmed for each launch.
- Native device authentication: streaming ANSI removal, current nine-character code, Copy Code, configured Chromium authorization, expiration/cancellation, same-home official verification and a sanitized PowerShell terminal. Unexpected code output fails clearly after a bounded wait.
- Guardian: bounded, read-only tool, authentication, configuration, system resource and installation checks. Monitoring is opt-in; no automatic repair.
- Recovery: eleven documented recipes, explicit previews and approval, encrypted settings backups, post-change verification and rollback when possible.
- Existing current-user DPAPI vault format, explicit encrypted backup/restore, timed secret reveal/copy and protection against another ordinary Windows account.
- Sanitized JSON diagnostic export, 200-event history retention, clear-history action, light/dark appearance, keyboard navigation and accessibility names.

COG uses neither ChatGPT Desktop nor Edge. It never asks for a ChatGPT password, extracts browser cookies, imports OAuth files, silently elevates privileges or reinstalls healthy tools. Installed COG operates independently of the source tree and old PowerShell repair scripts.

## Guides

[Beginner](docs/BEGINNER-GUIDE.md) · [Expert](docs/EXPERT-GUIDE.md) · [Installation](docs/INSTALLATION.md) · [Recovery](docs/RECOVERY.md) · [Authentication](docs/DEVICE-AUTH.md) · [Architecture](docs/ARCHITECTURE.md) · [Security](docs/SECURITY.md) · [Build](docs/BUILD.md) · [Test evidence](docs/TEST-RESULTS.md) · [Engineering report](docs/ENGINEERING-REPORT.md) · [Release notes](docs/RELEASE-NOTES.md)

## Boundaries

PATH/wrapper recovery selects a verified absolute executable for COG; it does not rewrite global PATH or npm wrappers. Credential-store information reports the allowlisted top-level config setting, not a guarantee about every effective CLI policy. Guardian does not prove server-side account entitlement or future request success. Browser distribution is confirmed by the operator because Chromium metadata alone does not prove an Ungoogled build. No independent beginner usability study or full screen-reader/high-DPI hardware matrix is claimed.


