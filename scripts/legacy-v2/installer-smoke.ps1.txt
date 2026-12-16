param([string]$Setup = "$PSScriptRoot\..\artifacts\release\COG-Setup.exe")
$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$target=Join-Path $workspace 'artifacts\install-test'
if(Test-Path -LiteralPath $target){throw 'Install-test destination already exists; inspect it before a rerun.'}
$checks=@()
function Check([string]$Name,[bool]$Passed){$script:checks += [pscustomobject]@{name=$Name;passed=$Passed};Write-Output "$Passed $Name";if(!$Passed){throw $Name}}
$codexRoot=if($env:CODEX_HOME){$env:CODEX_HOME}else{Join-Path $env:USERPROFILE '.codex'}
$before=@{}
foreach($name in @('auth.json','config.toml')){$file=Join-Path $codexRoot $name;if(Test-Path -LiteralPath $file){$before[$file]=(Get-FileHash -LiteralPath $file).Hash}}
$vaultFile=Join-Path $env:LOCALAPPDATA 'COG\vault.dpapi'
if(Test-Path -LiteralPath $vaultFile){$before[$vaultFile]=(Get-FileHash -LiteralPath $vaultFile).Hash}
try {
    $install=Start-Process -FilePath $Setup -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/DIR=$target") -WindowStyle Hidden -PassThru -Wait
    Check 'Installer exits successfully' ($install.ExitCode -eq 0)
    Check 'Installed executable exists' (Test-Path -LiteralPath (Join-Path $target 'COG.exe'))
    Check 'Desktop shortcut exists' (Test-Path -LiteralPath (Join-Path ([Environment]::GetFolderPath('Desktop')) 'COG.lnk'))
    Check 'Start menu shortcut exists' (Test-Path -LiteralPath (Join-Path ([Environment]::GetFolderPath('Programs')) 'COG.lnk'))
    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\gui-smoke.ps1" -Exe "$target\COG.exe" -Report "$workspace\artifacts\installed-gui-tests.json" -Terminal
    Check 'Installed GUI and terminal smoke pass' ($LASTEXITCODE -eq 0)
    $uninstall=Start-Process -FilePath "$target\unins000.exe" -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART') -WindowStyle Hidden -PassThru -Wait
    Check 'Uninstaller exits successfully' ($uninstall.ExitCode -eq 0)
    $deadline=(Get-Date).AddSeconds(15)
    while((Test-Path -LiteralPath "$target\COG.exe") -and (Get-Date) -lt $deadline){Start-Sleep -Milliseconds 500}
    Check 'Application removed' (!(Test-Path -LiteralPath "$target\COG.exe"))
    Check 'Desktop shortcut removed' (!(Test-Path -LiteralPath (Join-Path ([Environment]::GetFolderPath('Desktop')) 'COG.lnk')))
    Check 'Start menu shortcut removed' (!(Test-Path -LiteralPath (Join-Path ([Environment]::GetFolderPath('Programs')) 'COG.lnk')))
    foreach($file in $before.Keys){Check 'User-owned authentication/configuration unchanged' ((Test-Path -LiteralPath $file) -and (Get-FileHash -LiteralPath $file).Hash -eq $before[$file])}
    Check 'COG local data retained' (Test-Path -LiteralPath (Join-Path $env:LOCALAPPDATA 'COG'))
}
finally {[pscustomobject]@{dateUtc=[DateTime]::UtcNow.ToString('o');setupSha256=(Get-FileHash -LiteralPath $Setup).Hash;checks=$checks}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath "$workspace\artifacts\installer-tests.json"}
