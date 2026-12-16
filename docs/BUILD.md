# Building and verifying the Windows release

These instructions are for contributors. Running an existing release requires none of the build tools. See [installation](INSTALLATION.md) for user setup.

## Build environment

- Windows 11 x64, PowerShell 7.4 or newer, Git, and an interactive desktop for WPF and terminal tests.
- A .NET SDK matching [global.json](../global.json), currently the 11.0.1xx feature band with latest patch selection. The application targets `net10.0-windows`. The test applications need the .NET 10 desktop runtime. Release binaries include their own .NET runtime.
- An installed Inno Setup compiler. The reference build used Inno Setup 7.1.1. Set `$iscc` to the absolute path of your trusted `ISCC.exe` if it is outside PATH.
- Access to the NuGet packages and Windows runtime packs used in the build. The core library has a committed [dependency lock](../src/COG.Core/packages.lock.json). Warnings are treated as errors.
- For release verification, use a test machine with the toolchains and SDKs described in [verification](VERIFICATION.md), an available Windows Terminal, a compatible global npm Codex installation, GitHub CLI and room for several gigabytes of archives and staging. Download times and package sizes vary.

Run the commands from the repository root in an isolated checkout. Keep private build outputs and test files outside served or shared directories. COG's staging directory is git-ignored.

## Development build

```powershell
dotnet restore src/COG.Core --locked-mode
dotnet build src/COG -c Release
dotnet run --project tests/COG.InstallTests -c Release -- --isolated --development
```

The last command uses disposable profiles and controlled fixtures. The Windows-specific suite exercises real filesystem, process, DPAPI and activation behavior. The remaining suites include workstation-specific assertions. Running them on a new computer with no tools will produce missing prerequisites.

To test a smaller set on a computer with trusted Node.js, Git and Python installations, run the following command after the development build. It performs a local scan, runs the selected workloads, reloads the evidence and checks that a second scan still recognizes it.

```powershell
dotnet run --project tests/COG.InstallTests -c Release --no-build -- --lab --ids node,git,python
```

Choose supported IDs from the [provider table](PROVIDERS.md). A missing or untrusted selection will fail the run. The separate `Workstation` release group intentionally checks the reference machine's particular mix of healthy and incomplete tools. It expects two Java versions, distinct Android packages, an image metadata conflict and a Windows device reporting Code 43 alongside a functioning NVIDIA GPU. Use the smaller check or the graphical Test Lab elsewhere. Leave healthy installations and device settings intact.

## Publish into a fresh staging directory

```powershell
$run = 'candidate-' + [guid]::NewGuid().ToString('N')
$iscc = (Get-Command ISCC.exe -ErrorAction Stop).Source
& .\scripts\build.ps1 -Iscc $iscc -RunName $run
```

If using a scoped tool launcher, supply its absolute path with `-ToolLauncher`. It must support `-Id dotnet -ArgumentList`. This option is unnecessary with a normal local SDK.

[build.ps1](../scripts/build.ps1) builds the four harnesses, publishes the self-contained directory and compressed [single-file application](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview), collects runtime licenses, creates the portable ZIP and invokes [Inno Setup](../installer/COG.iss). It writes content manifests under `artifacts\<run>\evidence`. Its `release` subdirectory contains unverified build outputs. Changing source, tests, scripts or installer inputs requires a new run.

The public builds use separate [.NET output directories](https://learn.microsoft.com/en-us/dotnet/core/sdk/artifacts-output) and [disable debug symbols](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/compiler-options/code-generation#debugtype). [Binary verification](../scripts/CogBinaryPrivacy.cs) checks the managed PE debug directories, scans for local path markers and compares the embedded core DLL with the directory DLL. It inspects the actual compressed entries using the selected SDK's bundle offset and the [version 6 manifest](https://github.com/dotnet/runtime/blob/main/src/installer/managed/Microsoft.NET.HostModel/Bundle/Manifest.cs) and [entry format](https://github.com/dotnet/runtime/blob/main/src/installer/managed/Microsoft.NET.HostModel/Bundle/FileEntry.cs). A new bundle format requires explicit review.

## Exercise every distribution

For the version-specific release check, supply a previously verified v2 installer and separately verified comparison executables. The example uses these process-only variables, supplied by the validation operator.

| Variable | Expected value |
|---|---|
| `COG_TEST_V2_SETUP` | Published [v2.0.0 installer](https://github.com/chatgptopenaiagi/COG/releases/tag/v2.0.0). The script checks its known SHA-256. |
| `COG_TEST_CLI_178` | Isolated 0.178.0 Windows x64 executable. |
| `COG_TEST_CLI_169` | Isolated 0.169.0 Windows x64 executable. |

Use the [recorded comparison digests](COMPATIBILITY.md). Leave the system installation in place. The regression gate expects the public npm command on the reference machine to be 0.177.4. This is a fixed test matrix for 3.0.0, independent of how the application chooses supported launch options.

```powershell
$versions = @((Get-Command codex.cmd).Source, $env:COG_TEST_CLI_178, $env:COG_TEST_CLI_169)
$dist = @{
    RunName = $run
    Suite = 'All'
    Programming = $true
    CheckUpdates = $true
    CheckNotices = $true
    TestMxc = $true
    LegacyInstaller = $env:COG_TEST_V2_SETUP
    Codex = $versions
}
& .\scripts\test-distribution.ps1 @dist
& .\scripts\test-packages.ps1 -RunName $run -Group All
```

Run these two suites sequentially. Leave their disposable windows and test consoles alone. Do not enter real credentials. Setup registers a distinct validation installation and uninstalls it afterward. The v2 upgrade uses synthetic settings, an encrypted vault and a legacy backup. The single EXE runs with a reduced token, restricted PATH and a fresh profile. Its release check uses live publisher downloads without a pre-seeded cache. The test installs real private tools in temporary directories. It does not create a new operating system or Windows account.

The live CLI harness uses isolated homes, an in-process loopback response and official CLI commands. MXC checks write to an isolated folder. The package tests use publisher feeds and revalidate any content-addressed cache entries. They can run expensive builds, a small CUDA workload and Android cross-compilation. Review [the group definitions](../scripts/test-packages.ps1) before running them. Each group has separate evidence. Preserve raw evidence privately, including observed failures.

To investigate the old startup error separately, use [reproduce-v2.ps1](../scripts/reproduce-v2.ps1) with `-Exe` set to an isolated v2 application. Use the archived build with a separate profile.

## Release gate

```powershell
& .\scripts\export-providers.ps1 -Core ".\artifacts\$run\publish-3.0.0\COG.Core.dll" -Verify
& .\scripts\prepare-release.ps1 -RunName $run -SummaryOnly
& .\scripts\test-publication-audit.ps1
& .\scripts\audit-publication.ps1
```

Review the test records, update the documentation and commit the exact inputs. The assembly step requires a clean working tree. It checks the source archive against Git and validates the build and harness manifests again.

```powershell
& .\scripts\prepare-release.ps1 -RunName $run
& .\scripts\verify-release.ps1 -RunName $run -Phase Local
```

Only the resulting `verified` directory is the candidate attachment set. The publication scripts do not create a release. For an authorized release, use a new annotated tag on the tested commit, upload the set to a new draft and run the verifier with `-Phase Draft`. After publication use `-Phase Public` to check anonymous downloads against the local files, GitHub digests and manifest. Retain the verification receipt outside the source archive. Do not replace existing release assets silently.
