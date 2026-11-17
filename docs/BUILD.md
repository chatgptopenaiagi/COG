# Build and verify COG 1.1.0

Use Windows x64, .NET SDK 11.0.100, PowerShell 7.7+ and Inno Setup 7.1.1. global.json pins the SDK patch family. Projects retain net10.0-windows; self-contained publication includes the .NET 10 runtime. There are no third-party application NuGet packages.

Run pwsh -NoProfile -File scripts/build.ps1, supplying -Iscc with the installed compiler path if needed. This runs core, publication-audit and native GUI tests; publishes artifacts/publish-1.1.0; and builds COG-Setup-1.1.0-win-x64.exe, the identical COG-Setup.exe alias, and SHA256SUMS-1.1.0.txt. Authentication repair scripts are not packaged.

## Isolated installer validation

Run scripts/device-ux-install-test.ps1 -Action Install, then the installed GUI/core suites and operator-completed native authorization. Finish with -Action Uninstall.

The wrapper uses a unique /COGVALIDATION identifier and its required LOCALAPPDATA/COG-Validation directory. The actual installer uses a distinct application ID and shortcut names in this mode; ordinary setup retains COG's established identity. Private baselines store paths and integrity hashes only. Public reports expose equality results. The working installation, shortcuts, registration, settings, vault and authentication remain unchanged.

The historical installer-smoke.ps1 uses the ordinary application ID and shortcuts. Do not run it over a working installation.

COG.UiTests --installed <validation-directory> <report> loads the installed assemblies and exercises their real WPF dialog and native console viewer. The core runner is rerun with the installed core assembly. The normal installed executable is separately tested through Windows UI Automation.

## Native acceptance and release

scripts/device-ux-live-ui.ps1 starts and inspects the installed native dialog in a fresh isolated home. It invokes Copy Code and Open Authorization Page, recording only sanitized booleans/status. The human completes browser approval. scripts/device-ux-verify-auth.ps1 independently verifies official CLI status in that identical home/storage context and checks preservation of the original environment. No credentials are imported or copied.

Run scripts/verify-release.ps1, stage intended source/documentation/evidence, and run scripts/audit-publication.ps1. scripts/publish.ps1 -CheckOnly requires successful native acceptance, all final reports, preserved working authentication, matching installer integrity and completed uninstallation. It verifies the authenticated GitHub owner.

Commit verified source/reports, then run scripts/publish.ps1. It creates or reuses only public chatgptopenaiagi/COG, pushes without force and publishes v1.1.0 with installer, source archive and checksums. Private artifacts and authentication data are never uploaded as source.

## Installation and rollback

Ordinary setup installs per-user to LOCALAPPDATA/Programs/COG with Desktop/Start menu shortcuts and an uninstaller, without elevation. Uninstall retains settings, vault, browser profile and Codex home. Final validation preserved working 1.0.0; install 1.1.0 explicitly when ready to upgrade. The original installer remains in artifacts/rollback-1.0.0. Restore application binaries only for rollback; never replace Codex credentials.
