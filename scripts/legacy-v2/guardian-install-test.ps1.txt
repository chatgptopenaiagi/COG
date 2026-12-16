param([ValidateSet('Install','Verify','Uninstall')][string]$Action='Verify', [ValidatePattern('^guardian-[a-z-]+\.json$')][string]$StateFileName='guardian-install-state.json')
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$setup=Join-Path (Get-Location) 'artifacts/release/COG-Setup-2.0.0-win-x64.exe'
$stateFile=Join-Path (Join-Path (Get-Location) 'artifacts') $StateFileName
$reportFile=Join-Path (Get-Location) 'docs/verification/guardian-installer-tests.json'
$checks=@()
function Check([string]$Name,[bool]$Passed){$script:checks+=@([pscustomobject]@{name=$Name;passed=$Passed});Write-Output "$Passed $Name";if(!$Passed){throw $Name}}
function ProtectPaths {
    $settingsFile=Join-Path $env:LOCALAPPDATA 'COG/settings.json'
    $settings=Get-Content -LiteralPath $settingsFile -Raw|ConvertFrom-Json
    $paths=@($settingsFile,(Join-Path $settings.CodexHome 'auth.json'),(Join-Path $settings.CodexHome 'config.toml'),(Join-Path $env:LOCALAPPDATA 'COG/vault.dpapi'),(Join-Path ([Environment]::GetFolderPath('Desktop')) 'COG.lnk'),(Join-Path ([Environment]::GetFolderPath('Programs')) 'COG.lnk'))
    $paths+=@(Get-ChildItem -LiteralPath (Join-Path $env:LOCALAPPDATA 'Programs/COG') -Recurse -File|ForEach-Object FullName)
    @($paths|ForEach-Object{[pscustomobject]@{path=$_;exists=(Test-Path -LiteralPath $_);hash=if(Test-Path -LiteralPath $_){(Get-FileHash -LiteralPath $_).Hash}else{$null}}})
}
if($Action -eq 'Install'){
    if(Test-Path -LiteralPath $stateFile){throw 'An installer test already exists; verify or uninstall it before a new run.'}
    $id=[Guid]::NewGuid().ToString('N')
    $target=Join-Path $env:LOCALAPPDATA ('COG-Validation/'+$id)
    $baseline=ProtectPaths
    $state=[pscustomobject]@{id=$id;target=$target;setupSha256=(Get-FileHash -LiteralPath $setup).Hash;baseline=$baseline;checks=@();installed=$false}
    $state|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $stateFile
    $process=Start-Process -FilePath $setup -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/COGVALIDATION='+$id),('/DIR="'+$target+'"')) -WindowStyle Hidden -PassThru -Wait
    Check 'Isolated installer exits successfully' ($process.ExitCode -eq 0)
    $state.installed=$true
}else{
    $state=Get-Content -LiteralPath $stateFile -Raw|ConvertFrom-Json
    $checks=@($state.checks)
}
$expected=Join-Path $env:LOCALAPPDATA ('COG-Validation/'+$state.id)
if([IO.Path]::GetFullPath($state.target) -ne [IO.Path]::GetFullPath($expected) -or $state.id -notmatch '^[a-f0-9]{32}$'){throw 'Unexpected validation target; refusing file operations.'}
$target=$state.target
try{
    Check 'Test installer matches the recorded SHA-256' ((Get-FileHash -LiteralPath $setup).Hash -eq $state.setupSha256)
    if($Action -ne 'Uninstall'){
        Check 'Installed native executable exists' (Test-Path -LiteralPath (Join-Path $target 'COG.exe'))
        Check 'Installed native executable version is 2.0.0' ((Get-Item -LiteralPath (Join-Path $target 'COG.exe')).VersionInfo.ProductVersion -match '^2\.0\.0([+.]|$)')
        foreach($folder in @([Environment]::GetFolderPath('Desktop'),[Environment]::GetFolderPath('Programs'))){Check 'Isolated shortcut created without replacing COG shortcut' (Test-Path -LiteralPath (Join-Path $folder ('COG Validation '+$state.id+'.lnk')))}
        $payload=[IO.Path]::GetFullPath((Join-Path (Get-Location) 'artifacts/publish-2.0.0'))
        $differences=@(Get-ChildItem -LiteralPath $payload -Recurse -File|Where-Object{$relative=[IO.Path]::GetRelativePath($payload,$_.FullName);$installed=Join-Path $target $relative;!(Test-Path -LiteralPath $installed) -or (Get-FileHash -LiteralPath $_.FullName).Hash -ne (Get-FileHash -LiteralPath $installed).Hash})
        Check 'Every installed payload file matches the compiled publish payload' ($differences.Count -eq 0)
        Check 'No external authentication repair script packaged' (@(Get-ChildItem -LiteralPath $target -Recurse -File -Filter *.ps1).Count -eq 0)
        $runtime=Get-Content -LiteralPath (Join-Path $target 'COG.runtimeconfig.json') -Raw|ConvertFrom-Json
        Check 'Self-contained application retains .NET 10 runtime target' ($runtime.runtimeOptions.tfm -eq 'net10.0' -and $runtime.runtimeOptions.includedFrameworks.Count -ge 2)
    }else{
        $process=Start-Process -FilePath (Join-Path $target 'unins000.exe') -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART') -WindowStyle Hidden -PassThru -Wait
        Check 'Isolated uninstaller exits successfully' ($process.ExitCode -eq 0)
        $deadline=[DateTime]::UtcNow.AddSeconds(20)
        while((Test-Path -LiteralPath (Join-Path $target 'COG.exe')) -and [DateTime]::UtcNow -lt $deadline){Start-Sleep -Milliseconds 300}
        Check 'Validation application removed' (!(Test-Path -LiteralPath (Join-Path $target 'COG.exe')))
        foreach($folder in @([Environment]::GetFolderPath('Desktop'),[Environment]::GetFolderPath('Programs'))){Check 'Only validation shortcut removed' (!(Test-Path -LiteralPath (Join-Path $folder ('COG Validation '+$state.id+'.lnk'))))}
        $state.installed=$false
    }
    $changed=@($state.baseline|Where-Object{(Test-Path -LiteralPath $_.path) -ne $_.exists -or ($_.exists -and (Get-FileHash -LiteralPath $_.path).Hash -ne $_.hash)})
    Check 'Existing credentials settings vault shortcuts and working installation unchanged' ($changed.Count -eq 0)
}finally{
    $state.checks=$checks
    $state|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $stateFile
    [pscustomobject]@{dateUtc=[DateTime]::UtcNow.ToString('o');version='2.0.0';setupSha256=$state.setupSha256;validationMode=$true;installed=$state.installed;checks=$checks}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $reportFile
}

