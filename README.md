# COG — CLI ONLY GPT

Native Windows environment manager for the official OpenAI Codex CLI. COG provides local tool discovery, verified authentication status, interactive Chromium login, a DPAPI credential vault, GitHub CLI status, and visible PowerShell terminals.

COG is an independent utility. It has no dependency on, integration with, or launch path for the ChatGPT Desktop application.

## Current delivery status

Version **1.1.0** adds native visual device authentication: a large ANSI-free code display, **Copy Code**, **Open Authorization Page**, and an optional visible PowerShell terminal. No external authentication repair script is required or packaged.

Installed native authentication is **AUTOMATED-VERIFIED** in the same isolated `CODEX_HOME` after **USER-CONFIRMED** browser authorization. Regression, installed GUI, installer/uninstaller and preservation checks pass. The existing working installation and credentials were preserved during validation. See the exact test provenance below.

See [verification results](docs/TEST-RESULTS.md) and the [engineering report](docs/ENGINEERING-REPORT.md).

## Requirements

- Windows 11 x64.
- PowerShell 7.7 or newer.
- Official OpenAI Codex CLI, installed independently.
- Ungoogled Chromium for interactive login.
- Git and GitHub CLI for GitHub status.

The installer contains the .NET runtime. Microsoft Store and ChatGPT Desktop are not required. COG reuses installed tools; it does not install or update them.

## Install and run

Download `COG-Setup-1.1.0-win-x64.exe` and `SHA256SUMS-1.1.0.txt` from the [v1.1.0 release](https://github.com/chatgptopenaiagi/COG/releases/tag/v1.1.0). The local build also produces an identical `COG-Setup.exe` alias. The default per-user location is `%LOCALAPPDATA%\Programs\COG`. Setup creates Desktop and Start menu shortcuts and registers an uninstaller without requesting elevation. The installer is unsigned; verify its SHA-256.

On Home, check the detected tools and authentication status. Choose a working directory and select **OPEN CODEX CLI**. Normal mode explicitly selects `workspace-write` and `on-request` approvals. Full access requires both selecting the checkbox and confirming the launch; it retains on-request approvals and never elevates Windows privileges.

In **Browser & settings**, select the Ungoogled Chromium executable and confirm its distribution. Chromium version metadata alone cannot distinguish the Ungoogled build. Save the settings before login.

## ChatGPT login

COG always delegates authorization and credential storage to the official Codex CLI, launched through verified PowerShell 7.7+.

1. **Isolated device authorization** runs the official `codex login --device-auth`. Choose **Copy Code**, then **Open Authorization Page** to use selected Ungoogled Chromium. **Show PowerShell Terminal** opens the native clean-code viewer. Complete browser sign-in yourself; your account must allow device authorization.
2. **Standard browser login** runs `codex login`. On Windows, Codex uses the HTTPS default browser. COG allows this mode only when that browser resolves to the selected, confirmed Chromium executable. This mode uses that browser's normal profile; it does not import cookies.

COG does not change Windows default-browser associations. If the standard flow is blocked, use the isolated flow or change your default browser yourself. It never launches Edge as a fallback.

Starting login requires explicit confirmation. An already ChatGPT-authenticated home is recognized without starting another device login. Only one COG login runs at a time, including API-key login. Device login is bounded to 15 minutes or a shorter reported expiry; standard browser login remains bounded to ten minutes. Cancellation and completion clear the displayed code and COG-owned clipboard value. Copying clears after 30 seconds if the clipboard is unchanged. Retry creates a new attempt.

Success requires a successful process exit and official `codex login status` in the same frozen home and storage context. COG never infers authentication from a file's existence or a zero process exit alone. Local status cannot guarantee a future model request. See [native authentication details](docs/DEVICE-AUTH.md).

## Credential vault

Store user-supplied OpenAI API keys, third-party keys, service passwords, labels, and usernames. Never enter a ChatGPT account password. COG rejects service-password entries labeled ChatGPT or OpenAI.

The entire vault is encrypted with current-user Windows DPAPI, including labels and usernames. Reveal, copy, replace, delete, and applying an OpenAI key are explicit actions. Applying a key confirms replacement of Codex authentication and uses `codex login --with-api-key` over standard input. Other credential types are storage-only.

Revealed values clear after 15 seconds or when COG loses focus. Copied values are removed from the current clipboard after 30 seconds if unchanged; Windows clipboard history or other applications may retain copies.

## Build and verification

See [build instructions](docs/BUILD.md), [architecture](docs/ARCHITECTURE.md), [security](docs/SECURITY.md), and [release notes](docs/RELEASE-NOTES.md).

Uninstallation removes application binaries and shortcuts. It preserves Codex credentials and configuration, and retains `%LOCALAPPDATA%\COG` with your vault and browser profile.
