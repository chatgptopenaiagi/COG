# Build and installation

## Toolchain

Use Windows 11 x64, .NET SDK 10.0.404, PowerShell 7.7+, and Inno Setup 7.1.1 (or a compatible compiler). `global.json` pins the .NET SDK patch family. No third-party application NuGet packages are needed; .NET targeting/runtime packs may be restored from NuGet for self-contained publication.

Run from the repository:

```powershell
pwsh -NoProfile -File scripts/build.ps1 -Iscc 'C:\path\to\Inno Setup\ISCC.exe'
```

The script runs core verification, publishes a self-contained `win-x64` app, compiles `artifacts\release\COG-Setup.exe`, and writes `SHA256SUMS.txt`. Core integration checks require the supported local dependencies and an authenticated GitHub CLI session. They never submit a model request or use a real API key.

For isolated compilation without local integration prerequisites:

```powershell
dotnet build src/COG/COG.csproj -c Release
```

GUI automation uses Windows PowerShell only as the test host for UIAutomation assemblies. All application Codex launches still use PowerShell 7.7+.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/gui-smoke.ps1 -Terminal
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/installer-smoke.ps1
```

The GUI smoke test expects an existing ChatGPT-authenticated Codex home. The installer test uses a fresh `artifacts\install-test` directory, verifies shortcuts, installed GUI and real Codex launch, then uninstalls. It compares existing Codex authentication/configuration file hashes in memory and reports only equality. Do not run it over an existing COG installation: it uses the same application ID and shortcuts. Inspect any prior test directory before rerunning.

## Manual acceptance before release

1. Launch COG. Choose the known Ungoogled Chromium build and save settings.
2. Set Active Codex home to a new, empty absolute directory outside the repository; save and verify `CODEX LOGIN REQUIRED`.
3. Select isolated device authorization. Click LOGIN WITH CHATGPT and confirm. Read the code in the official terminal and complete browser login yourself. Check that COG reports ChatGPT authentication after the process ends.
4. Check cancellation and retry. Do not share screenshots containing codes or account details.
5. Standard browser flow can be tested separately only when the selected Chromium is the Windows HTTPS default. COG does not change this automatically.
6. Restore the original Codex home in settings. Keep the test home's credentials private; do not add them to Git.

Record human observations separately from automatic status checks in TEST-RESULTS.md and `docs/verification/auth-acceptance.json`. An isolated home's lack of credentials is not evidence against an existing working home. The committed release gate requires the separate fresh-login test.

For Mission 03, `scripts/mission03-auth.ps1` resumes the previously prepared isolated test home without changing COG settings. `-Action Start` launches the official device flow once, with file storage confined to that home and a new Chromium profile; `-Action Status` checks the identical home and records only sanitized status and preservation results. It never copies credentials. Local session paths and integrity hashes remain under ignored `artifacts/`.

Before publication, rerun the regression executable using the packaged `COG.Core.dll`, the publication-audit tests and the installed GUI test. Run `scripts/verify-release.ps1` to verify the retained installer hash and payload, then `scripts/publish.ps1 -CheckOnly`. Commit the verified source and reports before running `scripts/publish.ps1`. It checks both acceptance evidence types, existing GitHub owner authentication, all reports and installer integrity before any public write. It creates or reuses only the public `chatgptopenaiagi/COG`, pushes without force, and publishes the installer, source archive and checksum manifest.

## Installer behavior

Run the setup EXE for an interactive installation, or use Inno Setup's `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART` for deployment. Installation is per-user and does not install prerequisites, browsers or the Microsoft Store. Use Windows Installed Apps or the installed `unins000.exe` to remove COG. User data is retained.
