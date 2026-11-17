# Architecture

## Components

`src/COG` is a WPF desktop application targeting .NET 10 on Windows, built with SDK 11.0.100. `src/COG.Core` owns discovery, process execution, login coordination, streaming ANSI/code parsing, the native console viewer, status parsing, storage and GitHub status. `tests/COG.Tests` and `tests/COG.UiTests` verify core behavior and the real native dialog, including the installed assemblies. PowerShell scripts are engineering tooling; end-user authentication requires none of the repair/development scripts. Inno Setup creates the self-contained x64 installer.

The window has Home, Credential vault, Browser & settings, Diagnostics, and Activity views. Long-running subprocess checks are asynchronous. A dispatcher timer checks authentication every 120 seconds by default, configurable from 30 to 3600 seconds. Overlapping refreshes are skipped, and monitoring pauses during a COG login.

## Process boundary

Every Codex operation starts through an absolute PowerShell path with `-NoProfile`. PowerShell version is checked during discovery and before an interactive launch. Codex candidates must successfully report a `codex-cli` version. The selected home is supplied only to the child process through `CODEX_HOME`. Ambient OpenAI/Codex API-key and access-token environment variables are removed from children to prevent an unrelated environment credential from overriding the selected home.

PowerShell arguments are constructed using single-quoted literals with embedded quotes escaped. COG never builds commands from secret values. Background commands have bounded output and a 15-second deadline covering both process exit and output-stream completion. A descendant that retains an inherited output pipe cannot keep a check waiting beyond its deadline. A live parent process tree is terminated on timeout. Interactive terminals preserve standard input/output and have no redirected streams. COG never invokes `codex app` or an application-store launch command.

Discovery checks PATH, Program Files PowerShell installations, common npm native Codex package locations, Scoop, local bin, Chromium installation directories and uninstall registry entries. It lists candidate versions/paths and prefers the highest verified version, favoring the native executable over shims at the same version. A valid explicit selection takes precedence. Portable/custom locations require manual configuration; scanning every drive is deliberately not claimed.

## Authentication boundary

The official CLI owns OAuth, localhost callbacks, code exchanges, credential persistence and refresh. COG neither implements these protocols nor reads authentication files. Standard browser login opens a visible official CLI terminal. Native device login drains stdout/stderr, strips ANSI sequences, detects only the current code and expiry, and discards arbitrary output. The code is displayed in WPF and optionally a native console viewer over a current-user-only named pipe. The device browser opens a fixed official URL through selected Chromium.

The device coordinator snapshots the home and executable paths. Login and verification use that same context. Success requires a successful login exit and ChatGPT status from the official CLI. Already-authenticated homes skip new authorization. Cancellation, deadline, reported expiry, verification failure and retry have separate outcomes. Display/clipboard state is cleared when the attempt ends.

The standard flow checks Windows' documented `AssocQueryString` HTTPS association. It fails closed unless the executable equals the selected Chromium. Device flow uses `--device-auth` and a separate browser profile. The inspected Codex implementation sets browser auto-opening off for that flow, including its fallback. COG does not rely on the Windows-unsupported `BROWSER` variable.

A per-user global named mutex prevents concurrent COG instances across Windows sessions. An atomic login gate covers both browser and API-key logins. External CLI processes started outside COG remain outside its control.

GitHub CLI authentication is read as JSON filtered to nonsecret account fields. COG selects the active account and requires its explicit `success` state; `gh auth status --json` can exit zero even when authentication fails, so the exit code alone is insufficient.

## Persistence

`%LOCALAPPDATA%\COG\settings.json` contains paths, polling interval and browser confirmation only. `vault.dpapi` encrypts the entire vault with DPAPI current-user protection and atomic file replacement. `activity.log` contains only UTC timestamps and predefined event identifiers, rotating at 256 KB. `browser-profile` is an isolated Chromium profile managed by Chromium, not a credential source for COG.

COG directories have inheritance disabled and grant access to the current Windows SID. The installer uses a separate binaries directory and has no deletion rule targeting local data or any Codex home.

## References inspected

- [Official Codex CLI login implementation](https://github.com/openai/codex/blob/rust-v0.169.0/codex-rs/cli/src/login.rs)
- [Official Codex login server](https://github.com/openai/codex/blob/rust-v0.169.0/codex-rs/login/src/server.rs)
- [Windows browser resolution in webbrowser-rs](https://github.com/amodm/webbrowser-rs/blob/master/src/windows.rs)

Release 1.1.0 was checked against Codex CLI 0.169.0. Upstream output/browser changes require compatibility revalidation. Unknown status text is reported as an error.
