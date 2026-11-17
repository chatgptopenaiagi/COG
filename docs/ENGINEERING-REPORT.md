# COG engineering report

## Outcome

COG 1.0.0 has been implemented as a native WPF Windows x64 application in `C:\xampp\COG`. It has a working DPAPI vault, official Codex integration, PowerShell 7.7+ launch controls, Chromium configuration, bounded local authentication monitoring, GitHub CLI status, and activity logs. A self-contained Windows installer has been built and exercised through installation, application launch, terminal launch, and uninstallation.

This is a local release candidate. The full mission is not yet complete: a human must finish a fresh official ChatGPT browser login before the conditional public repository and release steps can proceed. No public GitHub repository or release has been created as part of this run.

## Existing environment preserved

The specified project directory did not exist, so no existing project was overwritten. Existing PowerShell, Codex CLI, Chromium, Git and GitHub CLI installations were reused. Inno Setup was added solely as a missing packaging tool after its downloaded installer signature was verified. No dependency was reinstalled. Codex authentication and configuration were unchanged across installer testing.

COG never integrated with, launched, installed, or read the private data of the ChatGPT Desktop application. It did not launch Microsoft Edge, change default-browser settings, import browser cookies, collect account passwords, or copy GitHub tokens.

## Implementation decisions

The application uses WPF and a self-contained .NET 10 runtime. It separates presentation from process/storage services. The credential vault encrypts both secret values and metadata before writing. Logging uses an allowlist of event names and excludes arbitrary subprocess output. User-owned state is stored separately from installed binaries and retained on uninstall.

The Windows Codex browser implementation does not support overriding the browser with the BROWSER environment variable. COG therefore offers the official device flow in an isolated Chromium profile, and allows standard `codex login` only when the selected Chromium is the Windows HTTPS handler. The user completes authorization. Browser provenance requires confirmation because Chromium's executable metadata does not identify the Ungoogled distribution reliably.

The local Git repository contains source, tests, architecture/security documentation, build/install instructions, release notes, and sanitized verification evidence. Build outputs and all private state are ignored. A guarded publication script is prepared for the requested `chatgptopenaiagi/COG` public repository and release, using the existing GitHub CLI session.

## Verification

The core executable suite passes 48 checks, including an inherited-output-pipe timeout regression and active-account GitHub status cases. Four additional publication-audit tests verify immutable staged content, historical content, and prohibited filenames. GUI automation verifies the visible window, navigation, existing ChatGPT status, responsive UI, and actual Codex child process launched through PowerShell 7.7. Browser smoke verifies an isolated Chromium window. Installer tests verify both shortcuts, installed GUI/terminal operation, uninstall success, removed binaries/shortcuts, and retained authentication/configuration.

See [TEST-RESULTS.md](TEST-RESULTS.md) and its JSON evidence for the precise boundaries. A local authentication status check is not a live server authorization test. Synthetic credentials exercised encryption and stdin mechanics without submitting real keys. Full browser sign-in, live API-key replacement, and cross-account DPAPI tests are not claimed as completed.

## Deliverables

- Source and local Git history: `C:\xampp\COG`.
- Installer: `artifacts\release\COG-Setup.exe`.
- Installer checksum: `artifacts\release\SHA256SUMS.txt`.
- Self-contained application: `artifacts\publish\COG.exe`.
- Installed application: `%LOCALAPPDATA%\Programs\COG\COG.exe`, with Desktop and Start menu shortcuts. It was reinstalled after the uninstall test, its executable hash matched the verified publish output, and it was launched visibly.
- Test evidence: `docs\verification` and local `artifacts` reports.
- Publication tooling: `scripts\audit-publication.ps1` and `scripts\publish.ps1`.

The current installer SHA-256 is recorded in `docs/verification/SHA256SUMS.txt` and bound to the installation-test report. Publication audit results cover staged source/documentation/evidence and committed history, with no credential patterns or prohibited private-state paths found.

## Remaining acceptance

Complete the browser-login procedure in a separate Codex home, record the actual outcome, and restore the original home. Once acceptance passes, update the release notes/status, rerun the publication audit, commit the reports, and publish the public repository and verified installer release. Existing authorization to publish is sufficient after the stated gate passes; no separate publication permission is needed.
