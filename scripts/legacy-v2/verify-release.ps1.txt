$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$checks=@()
function Check([string]$Name,[bool]$Passed){$script:checks+=@([pscustomobject]@{name=$Name;passed=$Passed});Write-Output "$Passed $Name";if(!$Passed){throw $Name}}
$setup='artifacts/release/COG-Setup-1.1.0-win-x64.exe'
$setupHash=(Get-FileHash -LiteralPath $setup).Hash.ToLowerInvariant()
$installer=Get-Content docs/verification/device-ux-installer-tests.json -Raw|ConvertFrom-Json
Check 'Final installer matches installation-test checksum' ($setupHash -eq $installer.setupSha256.ToLowerInvariant())
Check 'Installer alias COG-Setup.exe is identical' ((Get-FileHash artifacts/release/COG-Setup.exe).Hash -eq $setupHash)
$payload=[IO.Path]::GetFullPath((Join-Path (Get-Location) 'artifacts/publish-1.1.0'))
$manifest=@(Get-ChildItem -LiteralPath $payload -Recurse -File|ForEach-Object{
    $relative=[IO.Path]::GetRelativePath($payload,$_.FullName).Replace('\','/')
    if($_.Extension -notin @('.dll','.exe','.json') -or $relative -match '(^|/)(auth\.json|settings\.json|vault\.dpapi|browser-profile|\.codex)(/|$)'){throw 'Unexpected installer input'}
    if($_.Extension -eq '.json' -and $_.Name -notin @('COG.deps.json','COG.runtimeconfig.json')){throw 'Unexpected packaged JSON'}
    [pscustomobject]@{path=$relative;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant();length=$_.Length}
})
Check 'Payload contains only application and runtime files' ($manifest.Count -gt 0)
$runtime=Get-Content artifacts/publish-1.1.0/COG.runtimeconfig.json -Raw|ConvertFrom-Json
Check 'Self-contained target remains .NET 10' ($runtime.runtimeOptions.tfm -eq 'net10.0' -and $runtime.runtimeOptions.includedFrameworks.Count -ge 2)
Check 'Build SDK is installed .NET 11' ((dotnet --version) -eq '11.0.100')
Check 'Executable version is 1.1.0' ((Get-Item artifacts/publish-1.1.0/COG.exe).VersionInfo.ProductVersion -match '^1\.1\.0([+.]|$)')
Check 'Installed core regression used the packaged core assembly' ((Get-FileHash artifacts/device-ux-installed-core/COG.Core.dll).Hash -eq (Get-FileHash artifacts/publish-1.1.0/COG.Core.dll).Hash)
Check 'No external authentication repair script is packaged' (@(Get-ChildItem -LiteralPath $payload -Recurse -File -Filter *.ps1).Count -eq 0)
$files=@(git ls-files -co --exclude-standard|Sort-Object -Unique|Where-Object{[IO.Path]::GetExtension($_) -in @('.cs','.csproj','.props','.json','.md','.ps1','.iss','.xaml','.manifest') -or $_ -eq '.gitignore'})
Check 'Source documentation and reports contain no NUL corruption' (@($files|Where-Object{[IO.File]::ReadAllText((Join-Path (Get-Location) $_)).Contains([char]0)}).Count -eq 0)
$manifest|ConvertTo-Json -Depth 4|Set-Content docs/verification/device-ux-payload-manifest.json
[pscustomobject]@{dateUtc=[DateTime]::UtcNow.ToString('o');version='1.1.0';sdk='11.0.100';target='net10.0-windows';setupSha256=$setupHash;payloadFileCount=$manifest.Count;checks=$checks}|ConvertTo-Json -Depth 5|Set-Content docs/verification/device-ux-final-artifacts.json
