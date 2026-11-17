# COG 2.0.0 Beta engineering verification

**BETA SOFTWARE: Some issues remain under investigation.** The owner authorized the current tested build as a public GitHub prerelease, explicitly accepting the unresolved Chromium profile hash discrepancy. This does not convert the failed comparison into a pass. Publication must still pass source/history and artifact checks, and its public download must match the tested installer.

## Build and delivery

- Product version 2.0.0; file version 2.0.0.0; Release, win-x64, native WPF.
- SDK 11.0.100 builds net10.0-windows; self-contained Microsoft.NETCore.App and Microsoft.WindowsDesktop.App 10.0.15.
- Verified environment: Windows 11 build 29695, PowerShell 7.7.0, Codex CLI 0.169.0.
- Installer: COG-Setup-2.0.0-win-x64.exe, unsigned.
- SHA-256: `4cf83fd362cfecb942eb6f5bced4ca3e23875840b3969be13e6012428e65e946`.
- Installed payload matched every compiled payload file; the same installer hash passed installation and uninstallation. No product source changed after this build. Later changes concern engineering scripts, documentation and evidence.

## Implemented and exercised

Beginner/Expert modes, nine native navigation destinations, six readiness indicators, project/tool/terminal settings, explicit full-access choice, light/dark themes, keyboard/accessibility names and local explanations. Guardian performs bounded checks with opt-in monitoring. Eleven recovery recipes require diagnosis, preview, authorization, narrow changes and verification; COG settings have encrypted backups and supported rollback.

The current-user DPAPI vault format remains compatible. Reveal/copy and encrypted backup/restore require explicit action. Cross-account tests use synthetic credentials, a temporary ordinary account and guarded cleanup; working secrets were not copied.

Native device authentication includes ANSI cleaning, a large current code, Copy Code, configured Chromium, explicit states, cancellation/expiry/retry, overlap prevention, same-home official status verification and a compiled PowerShell viewer. No original repair script is needed. Temporary codes stay out of persistent diagnostics.

Workspace diagnostics distinguish an authenticated response from file-write success. Direct Codex and COG reproduced a default-backend read-only mismatch. Explicit MXC selection produced workspace-write context and exact output files in both routes. Recovery verifies a disposable native write and context before saving only the COG preference. The CLI's exact internal default-backend fallback reason remains unproven.

Configuration diagnostics compare bounded in-memory fingerprints against the session's first check. They identify safe setting groups, withhold arbitrary keys/values, report changes separately from corruption and do not rewrite global Codex configuration. Earlier changes cannot be inferred without an external baseline.

## Recorded tests

| Suite | Passed | Failed in final suite |
|---|---:|---:|
| Installed core regression | 175 | 0 |
| Installed native GUI, independent rerun | 65 | 0 |
| Actual executable/visible Codex integration | 15 | 0 |
| Cross-account vault isolation | 4 | 0 |
| Exact-installer lifecycle | 16 | 0 |
| Artifact/version/runtime/payload | 9 | 0 |
| Publication-audit self-tests | 4 | 0 |
| Direct/COG MXC exact-file comparison | 3 | 0 |
| Additional environment preservation | 11 | 1 |

There are 291 passing functional/package/security checks, plus 11 passing additional preservation checks and one failed browser-settings byte comparison. Default-backend negative controls remain failed historical observations. An initial concurrent installed GUI/console attempt failed; the complete independent rerun passed. Cross-account work and console/GUI probes should run separately. An oversized-config exception found in development was corrected and retested.

All fifteen requested failure categories have coverage through synthetic CLI flows, deterministic Guardian snapshots, process deadlines/jobs, corrupt settings, vault denial and overlapping-login tests. Installed GUI and terminal checks complement simulated beginner/expert journeys. No independent beginner usability study is claimed.

## Authentication and preservation

**AUTOMATED-VERIFIED:** same-home official CLI state ChatGpt, exit 0, installed native AlreadyAuthenticated dialog. A live authenticated model created COG-ONBOARDING.txt and its exact LF-terminated contents were checked independently. Exit 0 alone was not accepted.

**USER-CONFIRMED:** prior official browser authorization through COG 1.1.0. Fresh human authorization under 2.0 is not claimed. Existing authentication remained valid; no logout, credential copy, migration or replacement occurred.

**VERIFIED content difference:** working config.toml changed only at `tui.model_availability_nux."gpt-6.1-sol"`, 1 to 3. Replacing that integer in memory reproduces the original hash exactly. Official source, local startup logs and the COG/PowerShell/Codex parent chain attribute it to normal Codex tooltip persistence associated with the human-validation launch. No historical OS write audit identifies the person who launched it. The file was left untouched and the mismatch remains recorded. See [forensics](CONFIGURATION-FORENSICS.md) and guardian-config-investigation.json.

**FAILED byte comparison / UNRESOLVED attribution:** the already-running Chromium's Local State and Preferences differ from original fingerprints. Secure Preferences, browser executable, PowerShell, Codex executable/authentication, COG settings/vault and stable rollback artifacts matched their final-cycle baselines. Exact earlier browser key differences cannot be reconstructed from hashes alone. No COG causation or full-profile byte preservation is claimed. The owner accepted this observation for beta publication; guardian-browser-review.json and guardian-beta-decision.json retain the distinction. No browser data was reset or overwritten.

The original installation baseline still differs only in the investigated Codex config. The actual owner installation remains 1.0.0. Public stable v1.1.0 and rollback artifacts are preserved. The isolated 2.0 validation installation was uninstalled successfully, preserving user data and owner shortcuts.

## Publication and limits

Repository: https://github.com/chatgptopenaiagi/COG. Prerelease/tag: v2.0.0, title “COG 2.0.0 Beta | Codex Guardian”. The publication script preserves history and refuses unrelated failure exemptions. Public-access and download checks are recorded separately after upload; this pre-publication report alone is not evidence that upload succeeded.

Deferred/unverified: independent usability testing; complete screen-reader/high-DPI/Windows hardware coverage; fresh human 2.0 authorization; live GitHub reauthorization; a broad full-access live task; historical browser-change attribution. Synthetic API-key tests do not replace working OAuth credentials. The installer is unsigned; no SmartScreen approval or independent certification is claimed.

Next work: resolve the browser observation, improve repeatability of console automation, sign future installers and expand assisted accessibility/usability and sandbox compatibility testing.

A bounded four-minute observation subsequently recorded changes to Local State and Preferences while COG and its GUI harness were absent in all 110 samples. Only sanitized key names were retained. This verifies that later updates can occur without COG; it does not establish the exact original historical changes or erase the original mismatch.
