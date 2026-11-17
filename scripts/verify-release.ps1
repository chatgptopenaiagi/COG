$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$checks=@()
function Check([string]$Name,[bool]$Passed){$script:checks += [pscustomobject]@{name=$Name;passed=$Passed}; Write-Output "$Passed $Name"; if(!$Passed){throw $Name}}
$setupHash=(Get-FileHash artifacts/release/COG-Setup.exe -Algorithm SHA256).Hash.ToLowerInvariant()
$installReport=Get-Content docs/verification/installer-tests.json -Raw|ConvertFrom-Json
Check 'Installer is the previously installation-tested artifact' ($setupHash -eq $installReport.setupSha256.ToLowerInvariant())
Check 'Prior installation and uninstallation checks all passed' ($installReport.checks.Count -gt 0 -and @($installReport.checks|Where-Object{!$_.passed}).Count -eq 0)
$publishRoot=[IO.Path]::GetFullPath((Join-Path (Get-Location) 'artifacts/publish'))
$installedRoot=Join-Path $env:LOCALAPPDATA 'Programs/COG'
$manifest=@(Get-ChildItem -LiteralPath $publishRoot -Recurse -File|ForEach-Object{
    $relative=[IO.Path]::GetRelativePath($publishRoot,$_.FullName)
    if($relative -match '(^|[\\/])(auth\.json|settings\.json|vault\.dpapi|browser-profile|\.codex)([\\/]|$)' -or $_.Extension -notin @('.dll','.exe','.json')){throw 'Unexpected installer input; inspect without printing content.'}
    if($_.Extension -eq '.json'){
        if($_.Name -notin @('COG.deps.json','COG.runtimeconfig.json')){throw 'Unexpected packaged JSON file'}
        $null=Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json
    }
    [pscustomobject]@{path=$relative.Replace('\','/');sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant();length=$_.Length}
})
Check 'Installer inputs contain only application and runtime files' ($manifest.Count -gt 0)
$matches=@($manifest|Where-Object{$target=Join-Path $installedRoot $_.path; !(Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $target).Hash -ne $_.sha256}).Count -eq 0
Check 'All installed payload files match the preserved publish payload' $matches
$version=[Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $installedRoot 'COG.exe')).ProductVersion
Check 'Installed product version is 1.0.0' ($version -match '^1\.0\.0([+.]|$)')
$sourceDiff=@(git diff 4d75df5 -- src tests installer Directory.Build.props global.json)
if($LASTEXITCODE -ne 0){throw 'Cannot compare application source to tested baseline'}
Check 'Application and installer source unchanged from tested baseline' ($sourceDiff.Count -eq 0)
$testCore=(Get-FileHash artifacts/mission03-regression-run/COG.Core.dll).Hash
$publishCore=(Get-FileHash artifacts/publish/COG.Core.dll).Hash
Check 'Regression executable uses the same core assembly as the installer' ($testCore -eq $publishCore)
$textFiles=@(git ls-files -co --exclude-standard|Sort-Object -Unique|Where-Object{[IO.Path]::GetExtension($_) -in @('.cs','.csproj','.props','.json','.md','.ps1','.iss','.xaml','.manifest') -or $_ -eq '.gitignore'})
$nullFiles=@($textFiles|Where-Object{[IO.File]::ReadAllText((Join-Path (Get-Location) $_)).Contains([char]0)})
# The report being regenerated may be the recovered zero-filled placeholder.
$nullFiles=@($nullFiles|Where-Object{$_ -ne 'docs/verification/final-artifact-verification.json'})
Check 'Publication source and documentation contain no NUL corruption' ($nullFiles.Count -eq 0)
$manifest|ConvertTo-Json -Depth 3|Set-Content docs/verification/payload-manifest.json
$report=[ordered]@{dateUtc=[DateTime]::UtcNow.ToString('o');version='1.0.0';setupSha256=$setupHash;applicationSourceBaseline='4d75df5';payloadFileCount=$manifest.Count;rebuilt=$false;reinstalled=$false;installerLifecycle='Prior successful install/uninstall evidence reused only after exact installer SHA-256 match; not rerun over the working installation.';checks=$checks}
$report|ConvertTo-Json -Depth 5|Set-Content docs/verification/final-artifact-verification.json
