# COG engineering report

## Outcome

COG 1.0.0 has been implemented as a native WPF Windows x64 application in `C:\xampp\COG`. It has a working DPAPI vault, official Codex integration, PowerShell 7.7+ launch controls, Chromium configuration, bounded local authentication monitoring, GitHub CLI status, and activity logs. A self-contained Windows installer has been built and exercised through installation, application launch, terminal launch, and uninstallation.

The owner has explicitly confirmed successful real-world login through COG and successful application use: **USER-CONFIRMED SUCCESSFUL**. The separate isolated-home fresh-login test is **NOT YET VERIFIED** and remains mandatory under the committed release criteria. Its initial unauthenticated state does not invalidate the working session. Public publication is conditional on that test and the final checks.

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

Mission 03 runs official device authorization directly in the previously prepared isolated Codex home, with file credential storage and a new Chromium profile. COG settings remain pointed at the original working home. Verification records only status, exit code, same-home identity and protected-file equality. The owner completes browser authorization; no existing credential is copied, moved, replaced or logged out.

Eight zero-filled tracked documentation/evidence/script files were preserved locally and recovered from Git; two zero-filled untracked evidence files were preserved and regenerated. Application source and installer source remain unchanged. The release uses the existing installer; no component was rebuilt and no software was reinstalled. Fresh regression runs cover the packaged core assembly (48 checks), publication audit (4 checks), installed GUI/terminal (10 checks), and artifact integrity (8 checks). The earlier installer lifecycle evidence remains explicitly dated and valid only for the matching SHA-256.
