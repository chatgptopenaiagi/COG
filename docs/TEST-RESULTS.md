# COG 1.1.0 verification

Date: 2026-11-17. Windows x64; .NET SDK 11.0.100; self-contained net10.0-windows application. Existing PowerShell 7.7.0, Codex CLI 0.169.0, Ungoogled Chromium, Git and GitHub CLI were reused.

## Authentication provenance

- Original working COG login/application and clean PowerShell reference script: USER-CONFIRMED SUCCESSFUL.
- Browser authorization during the installed native COG 1.1.0 test: USER-CONFIRMED SUCCESSFUL.
- Installed native dialog plus independent official CLI status in the identical isolated home: AUTOMATED-VERIFIED, ChatGpt, exit code 0. Both used file credential storage in that home.
- Existing credentials, settings, vault, shortcuts and working installation: AUTOMATED-VERIFIED unchanged. The original home still reports ChatGPT authentication.

An empty test home reporting Not logged in never implied failure of the working session. Historical Mission 03 evidence retains its original scope; successful 1.1.0 native acceptance uses its own isolated home.

## Final checks

| Suite | Result | Evidence |
|---|---|---|
| Core regression against installed core assembly | 94/94 pass | [Core](verification/device-core-installed-tests.json) |
| Native dialog using installed COG assemblies | 37/37 pass | [Device GUI](verification/device-ui-installed-tests.json) |
| Installed main window and real Codex terminal | 10/10 pass | [Installed GUI](verification/device-ux-installed-gui-tests.json) |
| Exact installer install/uninstall and preservation | 16/16 pass | [Installer](verification/device-ux-installer-tests.json) |
| Real native code, copy, cleanup and authentication | 10/10 pass | [Live GUI](verification/device-ux-live-ui.json) |
| Payload, version, SDK/target and installer integrity | 9/9 pass | [Artifacts](verification/device-ux-final-artifacts.json) |
| Publication-audit regression | 4/4 pass | [Audit](verification/publication-audit-tests.json) |

These are 180 passing assertions. The live browser authorization step was performed by the operator, not unattended automation. The source-build GUI suite additionally passed 36 checks.

Core tests cover split ANSI CSI/OSC/DCS sequences, bounded output, code formats and boundaries, stdout/stderr, clipboard ownership, cancellation, expiry, timeout, retry, overlapping login prevention, API/device gate sharing, initial authenticated/error states, false success and frozen-home verification. Existing vault, process, browser and GitHub regressions remain covered.

GUI tests render the real WPF dialog, invoke Copy Code, inspect its font/value, exercise all terminal states and read the visible PowerShell console buffer. Fixture codes are synthetic and never submitted to an authentication service. Live reports contain only booleans and allowlisted status; the real code was absent from activity logs, settings, staged changes and committed history.

The release installer was exercised with a separate validation application ID, directory and shortcuts. Its exact bytes were tested through installation, launch, native authentication and removal. The working COG 1.0.0 installation and registration remain present; the validation installation was removed. No credential or browser profile was copied, moved, logged out or deleted.

## Unverified functionality

The installer is unsigned. No live model request, paid API-key replacement, second-Windows-user DPAPI test, standard-browser end-to-end login, SmartScreen reputation or exhaustive Windows patch-level matrix is claimed. Local status cannot guarantee future server authorization. Clipboard history or other apps may retain copied text. The optional COG-Mission-Device-Code-UX.md was not present; the supplied mission requirements and reference script were used.
