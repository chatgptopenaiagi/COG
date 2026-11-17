param([string]$Iscc = "$PSScriptRoot\..\artifacts\inno\ISCC.exe")
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet run --project tests/COG.Tests -c Release -- artifacts/core-tests.json
if ($LASTEXITCODE -ne 0) { throw 'Core verification failed' }
& (Join-Path $PSHOME 'pwsh.exe') -NoProfile -File "$PSScriptRoot\test-publication-audit.ps1"
if ($LASTEXITCODE -ne 0) { throw 'Publication audit verification failed' }
dotnet publish src/COG/COG.csproj -c Release -r win-x64 --self-contained true -o artifacts/publish -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
if (!(Test-Path -LiteralPath $Iscc)) { throw 'Supply the path to an installed Inno Setup ISCC.exe using -Iscc.' }
& $Iscc /Q installer/COG.iss
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed' }
Get-FileHash artifacts/release/COG-Setup.exe -Algorithm SHA256 | ForEach-Object { "$($_.Hash.ToLower())  COG-Setup.exe" } | Set-Content artifacts/release/SHA256SUMS.txt
