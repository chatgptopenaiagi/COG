param([string]$Iscc = "$PSScriptRoot\..\artifacts\inno\ISCC.exe")
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet run --project tests/COG.Tests -c Release -- artifacts/core-tests.json
if ($LASTEXITCODE -ne 0) { throw 'Core verification failed' }
& (Join-Path $PSHOME 'pwsh.exe') -NoProfile -File "$PSScriptRoot\test-publication-audit.ps1"
if ($LASTEXITCODE -ne 0) { throw 'Publication audit verification failed' }
dotnet run --project tests/COG.UiTests -c Release -- artifacts/device-ui-tests.json
if ($LASTEXITCODE -ne 0) { throw 'Native device-login GUI verification failed' }
dotnet publish src/COG/COG.csproj -c Release -r win-x64 --self-contained true -o artifacts/publish-2.0.0 -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
if (!(Test-Path -LiteralPath $Iscc)) { throw 'Supply the path to an installed Inno Setup ISCC.exe using -Iscc.' }
& $Iscc /Q installer/COG.iss
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed' }
Get-FileHash artifacts/release/COG-Setup-2.0.0-win-x64.exe -Algorithm SHA256 | ForEach-Object { "$($_.Hash.ToLower())  COG-Setup-2.0.0-win-x64.exe" } | Set-Content artifacts/release/SHA256SUMS-2.0.0.txt
Copy-Item -LiteralPath artifacts/release/COG-Setup-2.0.0-win-x64.exe -Destination artifacts/release/COG-Setup.exe

