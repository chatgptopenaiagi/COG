param([ValidateSet('Start','Inspect','OpenPage','Terminal','Cancel','Close')][string]$Action='Inspect')
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$sessionPath=Join-Path (Get-Location) 'artifacts/device-ux-live-session.json'
$reportPath=Join-Path (Get-Location) 'docs/verification/device-ux-live-ui.json'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,PresentationCore
if($Action -eq 'Start'){
    if(Test-Path -LiteralPath $sessionPath){throw 'A native acceptance session already exists. Inspect it before starting another.'}
    $installation=Get-Content artifacts/device-ux-install-state.json -Raw|ConvertFrom-Json
    if(!$installation.installed){throw 'The validation installation is not present.'}
    $testHome=Join-Path $env:LOCALAPPDATA ('COG-Device-UX-Acceptance/'+[Guid]::NewGuid().ToString('N')+'/codex-home')
    $null=New-Item -ItemType Directory -Path $testHome -Force
    $exe=Join-Path $installation.target 'COG.exe'
    $app=Start-Process -FilePath $exe -ArgumentList @('--device-login','--codex-home',('"'+$testHome+'"')) -PassThru
    [pscustomobject]@{processId=$app.Id;testHome=$testHome;executable=$exe;startedUtc=[DateTime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content -LiteralPath $sessionPath
    Write-Output 'Installed native COG device-login dialog launched in a separate Codex home.'
    exit
}
$session=Get-Content -LiteralPath $sessionPath -Raw|ConvertFrom-Json
$app=Get-Process -Id $session.processId -ErrorAction SilentlyContinue
if(!$app -and $Action -eq 'Close'){Write-Output 'Native login dialog is already closed.';exit}
if(!$app){throw 'Native login dialog has closed; use the saved result and same-home CLI verification.'}
$app.Refresh()
if($app.MainWindowHandle -eq 0){throw 'Native login window is not ready yet.'}
$window=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
$scope=[Windows.Automation.TreeScope]::Descendants
function FindId([string]$id){$window.FindFirst($scope,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::AutomationIdProperty,$id)))}
function InvokeId([string]$id){$control=FindId $id;if(!$control -or !$control.Current.IsEnabled){throw 'Required native control is unavailable.'};$control.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
switch($Action){
    'OpenPage'{InvokeId 'OpenAuthorizationPage';Write-Output 'Opened the official authorization page through the selected Chromium.';exit}
    'Terminal'{InvokeId 'ShowDeviceTerminal';Write-Output 'Opened the native sanitized-code PowerShell terminal.';exit}
    'Cancel'{InvokeId 'CancelDeviceLogin';Write-Output 'Native login cancellation requested.';exit}
    'Close'{$null=$app.CloseMainWindow();Write-Output 'Native login dialog closed.';exit}
}
$codeElement=FindId 'DeviceCode'
$code=[string]$codeElement.Current.Name
$valid=$code -cmatch '^(?:[A-Z0-9]{4}-[A-Z0-9]{5}|[A-Z0-9]{9})$'
$stateElement=FindId 'DeviceLoginState'
$state=[string]$stateElement.Current.Name
$checks=@()
if(Test-Path -LiteralPath $reportPath){$checks=@((Get-Content -LiteralPath $reportPath -Raw|ConvertFrom-Json).checks)}
function Check([string]$name,[bool]$passed){if(!@($script:checks|Where-Object{$_.name -eq $name}).Count){$script:checks+=@([pscustomobject]@{name=$name;passed=$passed})};if(!$passed){throw $name}}
Check 'Installed native dialog is visible and responsive' ($window.Current.IsOffscreen -eq $false -and $app.Responding)
if($valid){
    Check 'Real current attempt shows nine alphanumeric characters without ANSI' ($code.Replace('-','').Length -eq 9 -and !$code.Contains([char]27))
    InvokeId 'CopyDeviceCode'
    $clipboardDeadline=[DateTime]::UtcNow.AddSeconds(3)
    do { Start-Sleep -Milliseconds 100; $copied=[Windows.Clipboard]::GetText() -ceq $code } until($copied -or [DateTime]::UtcNow -ge $clipboardDeadline)
    Check 'Native Copy Code copies the exact current value' $copied
    foreach($name in @('activity.log','settings.json')){
        $file=Join-Path $env:LOCALAPPDATA ('COG/'+$name)
        Check ('Real device code absent from '+$name) (!(Test-Path -LiteralPath $file) -or !([IO.File]::ReadAllText($file).Contains($code)))
    }
    $found=$false
    foreach($object in @(git rev-list --objects --all)){
        $hash=($object -split ' ',2)[0]
        if((git cat-file -t $hash) -ne 'blob'){continue}
        $content=(git cat-file blob $hash) -join "`n"
        if($content.Contains($code)){$found=$true;break}
    }
    Check 'Real device code absent from committed Git history' (!$found)
    Check 'Real device code absent from staged changes' (!((git diff --cached) -join "`n").Contains($code))
    $code=$null
}
$verified=$state -eq 'Signed in with ChatGPT. Verified by the official Codex CLI.'
if($verified){
    Check 'Native dialog reports verified ChatGPT sign-in' $true
    Check 'Successful native dialog clears temporary code' (!$valid)
    Check 'Successful native dialog disables Copy Code' (!(FindId 'CopyDeviceCode').Current.IsEnabled)
}
[pscustomobject]@{dateUtc=[DateTime]::UtcNow.ToString('o');version='1.1.0';result=if($verified){'AUTOMATED-VERIFIED'}else{'NOT YET VERIFIED'};state=$state;checks=$checks}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $reportPath
[pscustomobject]@{codeVisible=$valid;nativeLoginVerified=$verified;state=$state;checkCount=$checks.Count}|ConvertTo-Json
