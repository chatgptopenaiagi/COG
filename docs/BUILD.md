# Build and validation

Use Windows 11 x64, the installed .NET SDK 11.0.100 selected by global.json, PowerShell 7.7+, official Codex CLI, Git, GitHub CLI, configured Chromium and Inno Setup. The application targets net10.0-windows; publishing includes Microsoft.NETCore.App and Microsoft.WindowsDesktop.App 10.0.15. Healthy tools need not be reinstalled.

```powershell
pwsh -NoProfile -File scripts/build.ps1 -Iscc C:\Path\To\ISCC.exe
```

This runs core, publication-audit and native GUI suites, then publishes `artifacts/publish-2.0.0/COG.exe` and builds `artifacts/release/COG-Setup-2.0.0-win-x64.exe`, its COG-Setup.exe alias and installer checksums. Core integration checks expect existing local Codex and GitHub CLI status; synthetic authentication scenarios do not change real credentials. GUI tests open controlled native dialogs and an isolated Chromium profile.

Release acceptance additionally runs `guardian-install-test.ps1` Install/Verify/Uninstall, installed core and GUI harnesses, `guardian-gui-smoke.ps1`, `guardian-auth-acceptance.ps1`, `test-cross-account.ps1`, `verify-guardian-release.ps1` and publication audits. Cross-account verification needs an already elevated engineering test session to create/remove its temporary ordinary account; the product never elevates itself. Release publication is gated on final reports and matching hashes.

The GUI harness supports `--installed <installation-directory> <report.json>` and resolves COG assemblies from that installation. Stage only the harness exe/dll/deps/runtimeconfig files in a separate directory. Installed core tests use the installed COG.Core.dll. Tests run without the original external repair script. Private artifacts and authentication state remain ignored by Git.

`publish-guardian.ps1 -CheckOnly -Beta` validates release gates. After committing verified source and evidence, publication creates a Git source archive, SHA256SUMS.txt, preserves repository history, pushes the 2.0 branch and updates main by fast-forward before releasing v2.0.0. Stable v1.1.0 remains available.

Run cross-account tests separately from native GUI/console probes. The final suite includes configuration-change, oversized-file and privacy checks. Browser preservation comparisons must declare their scope: an actively used browser can update runtime preference data independently of COG; retain raw hash changes and never silently reset the baseline.


The v2.0.0 prerelease uses -Beta and the recorded owner decision. Only the specific unresolved browser hash comparison is accepted; it remains failed in the evidence. A stable release or any additional failing check is blocked. Product source is unchanged after the tested installer build.
