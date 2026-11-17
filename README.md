# COG — CLI ONLY GPT

Native Windows environment manager for the official OpenAI Codex CLI. COG provides local tool discovery, verified authentication status, interactive Chromium login, a DPAPI credential vault, GitHub CLI status, and visible PowerShell terminals.

COG is an independent utility. It has no dependency on, integration with, or launch path for the ChatGPT Desktop application.

## Current delivery status

Version 1.0.0 is the Mission 03 release candidate. The owner personally logged in through the Windows application and successfully used it: **USER-CONFIRMED SUCCESSFUL**. This human acceptance is distinct from the separate isolated-home authentication test, which is **NOT YET VERIFIED**. An empty test home's `Not logged in` result says nothing about the owner's working COG session.

Final core, installed GUI, terminal, and publication-audit regression checks pass. The existing installer and installation are preserved; no working component was rebuilt or reinstalled. Publication remains conditional on the mandatory isolated-home test and final release audit.

See [verification results](docs/TEST-RESULTS.md) and the [engineering report](docs/ENGINEERING-REPORT.md).

## Requirements

- Windows 11 x64.
- PowerShell 7.7 or newer.
- Official OpenAI Codex CLI, installed independently.
- Ungoogled Chromium for interactive login.
- Git and GitHub CLI for GitHub status.

The installer contains the .NET runtime. Microsoft Store and ChatGPT Desktop are not required. COG reuses installed tools; it does not install or update them.

## Install and run

Run `COG-Setup.exe`. The default per-user location is `%LOCALAPPDATA%\Programs\COG`. Setup creates Desktop and Start menu shortcuts and registers an uninstaller. It does not request elevation.

On Home, check the detected tools and authentication status. Choose a working directory and select **OPEN CODEX CLI**. Normal mode explicitly selects `workspace-write` and `on-request` approvals. Full access requires both selecting the checkbox and confirming the launch; it retains on-request approvals and never elevates Windows privileges.

In **Browser & settings**, select the Ungoogled Chromium executable and confirm its distribution. Chromium version metadata alone cannot distinguish the Ungoogled build. Save the settings before login.

## ChatGPT login

COG always delegates authorization and credential storage to the official Codex CLI, launched through verified PowerShell 7.7+.

1. **Isolated device authorization** runs `codex login --device-auth` and opens `https://auth.openai.com/codex/device` in the selected Chromium with a separate COG profile. Read the code in the official terminal and finish sign-in yourself. Your account must allow device authorization.
2. **Standard browser login** runs `codex login`. On Windows, Codex uses the HTTPS default browser. COG allows this mode only when that browser resolves to the selected, confirmed Chromium executable. This mode uses that browser's normal profile; it does not import cookies.

COG does not change Windows default-browser associations. If the standard flow is blocked, use the isolated flow or change your default browser yourself. It never launches Edge as a fallback.

Starting login requires explicit confirmation because official Codex can replace authentication in the selected Codex home. Only one COG login runs at a time. Login is bounded to ten minutes and can be cancelled. When the process ends, COG runs `codex login status`; it never infers authentication from a file's existence. Local status is not proof that the server will accept a future request.

## Credential vault

Store user-supplied OpenAI API keys, third-party keys, service passwords, labels, and usernames. Never enter a ChatGPT account password. COG rejects service-password entries labeled ChatGPT or OpenAI.

The entire vault is encrypted with current-user Windows DPAPI, including labels and usernames. Reveal, copy, replace, delete, and applying an OpenAI key are explicit actions. Applying a key confirms replacement of Codex authentication and uses `codex login --with-api-key` over standard input. Other credential types are storage-only.

Revealed values clear after 15 seconds or when COG loses focus. Copied values are removed from the current clipboard after 30 seconds if unchanged; Windows clipboard history or other applications may retain copies.

## Build and verification

See [build instructions](docs/BUILD.md), [architecture](docs/ARCHITECTURE.md), [security](docs/SECURITY.md), and [release notes](docs/RELEASE-NOTES.md).

Uninstallation removes application binaries and shortcuts. It preserves Codex credentials and configuration, and retains `%LOCALAPPDATA%\COG` with your vault and browser profile.
