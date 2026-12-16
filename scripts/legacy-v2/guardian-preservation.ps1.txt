param([ValidateSet('Capture','Verify')][string]$Action)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$statePath='artifacts/guardian-final-preservation.json'
$settings=Get-Content -LiteralPath (Join-Path $env:LOCALAPPDATA 'COG/settings.json') -Raw|ConvertFrom-Json
if($Action -eq 'Capture'){
    if(Test-Path -LiteralPath $statePath){throw 'Preserve the existing baseline instead of overwriting it.'}
    $paths=@(
        @{category='PowerShell executable';path=$settings.PowerShellPath},
        @{category='Codex executable';path=$settings.CodexPath},
        @{category='Chromium executable';path=$settings.BrowserPath},
        @{category='COG settings';path=(Join-Path $env:LOCALAPPDATA 'COG/settings.json')},
        @{category='Current Codex configuration';path=(Join-Path $settings.CodexHome 'config.toml')},
        @{category='Codex authentication file';path=(Join-Path $settings.CodexHome 'auth.json')},
        @{category='Credential vault';path=(Join-Path $env:LOCALAPPDATA 'COG/vault.dpapi')}
    )
    $browserRoot=Join-Path $env:LOCALAPPDATA 'Chromium/User Data'
    $paths+=@{category='Browser settings';path=(Join-Path $browserRoot 'Local State')}
    foreach($directory in @(Get-ChildItem -LiteralPath $browserRoot -Directory|Where-Object Name -Match '^(Default|Profile \d+)$')){
        foreach($name in @('Preferences','Secure Preferences')){$paths+=@{category='Browser settings';path=(Join-Path $directory.FullName $name)}}
    }
    $paths+=@(Get-ChildItem artifacts/rollback-1.1.0 -File|ForEach-Object {@{category='Stable 1.1.0 rollback artifact';path=$_.FullName}})
    $state=[ordered]@{capturedUtc=[DateTime]::UtcNow.ToString('O');files=@($paths|ForEach-Object {[ordered]@{category=$_.category;path=$_.path;exists=(Test-Path -LiteralPath $_.path);hash=if(Test-Path -LiteralPath $_.path){(Get-FileHash -LiteralPath $_.path).Hash}else{$null}}})}
    $state|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $statePath
    Write-Output 'Captured private final-cycle preservation fingerprints; no credentials or browser contents copied.'
    exit 0
}
$state=Get-Content -LiteralPath $statePath -Raw|ConvertFrom-Json
$checks=@($state.files|Group-Object category|ForEach-Object {
    $changed=@($_.Group|Where-Object{(Test-Path -LiteralPath $_.path) -ne $_.exists -or ($_.exists -and (Get-FileHash -LiteralPath $_.path).Hash -ne $_.hash)})
    [ordered]@{name=$_.Name;passed=($changed.Count -eq 0);files=$_.Count}
})
$original=Get-Content artifacts/guardian-install-state-iteration1.json -Raw|ConvertFrom-Json
$originalChanges=@($original.baseline|Where-Object{(Test-Path -LiteralPath $_.path) -ne $_.exists -or ($_.exists -and (Get-FileHash -LiteralPath $_.path).Hash -ne $_.hash)})
$checks+=@{name='Original run-wide baseline differs only by investigated Codex config';passed=($originalChanges.Count -eq 1 -and [IO.Path]::GetFileName($originalChanges[0].path) -eq 'config.toml')}
git merge-base --is-ancestor 2f4fe54d8f5275526256efb40a85dc0286508c2f HEAD
$checks+=@{name='Stable source history retained';passed=($LASTEXITCODE -eq 0)}
$checks+=@{name='Working installed COG remains 1.0.0';passed=((Get-Item -LiteralPath (Join-Path $env:LOCALAPPDATA 'Programs/COG/COG.exe')).VersionInfo.ProductVersion -like '1.0.0*')}
$report=[ordered]@{dateUtc=[DateTime]::UtcNow.ToString('O');baselineCapturedUtc=$state.capturedUtc;checks=$checks;originalConfigurationByteIdentical=$false;originalConfigurationFinding='Retained: tooltip display counter 1 to 3; see guardian-config-investigation.json';browserScope='Configured executable and known Chromium Local State/Preferences/Secure Preferences hashes, plus isolated test launch arguments. Cookies/passwords were not inspected. No earlier full browser-profile baseline is available.';stableApplication='Public and rollback release 1.1.0 preserved. Owner installation is actually 1.0.0 and was not upgraded.'}
$report|ConvertTo-Json -Depth 7|Set-Content docs/verification/guardian-preservation.json
if(@($checks|Where-Object{!$_.passed}).Count){throw 'Preservation verification failed; inspect category-level results without exposing contents.'}
Write-Output ('PASS '+$checks.Count+' preservation checks; original config mismatch remains explicitly recorded.')
