param([switch]$ModelTask)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$installation=Get-Content artifacts/guardian-install-state.json -Raw|ConvertFrom-Json
Add-Type -Path (Join-Path $installation.target 'COG.Core.dll')
$session=Get-Content artifacts/device-ux-live-session.json -Raw|ConvertFrom-Json
$settings=[Cog.Settings]::Load();$originalHome=$settings.CodexHome
if([IO.Path]::GetFullPath($session.testHome) -eq [IO.Path]::GetFullPath($originalHome)){throw 'Acceptance home must remain separate.'}
$settings.CodexHome=$session.testHome
$status=[Cog.Processes]::Run([Cog.Processes]::Codex($settings,$false,[string[]]@('-c','cli_auth_credentials_store="file"','login','status')),15,[Threading.CancellationToken]::None).GetAwaiter().GetResult()
$auth=[Cog.AuthStatus]::Parse($status)
if($auth.State -ne [Cog.AuthState]::ChatGpt -or $status.ExitCode -ne 0){throw 'Previously authorized acceptance home is not verified; do not infer success or copy credentials.'}
$app=Start-Process -FilePath (Join-Path $installation.target 'COG.exe') -ArgumentList @('--device-login','--codex-home',('"'+$session.testHome+'"')) -WindowStyle Normal -PassThru
$dialogVerified=$false;$sameHome=$false
try{
    $deadline=[DateTime]::UtcNow.AddSeconds(45)
    do{
        Start-Sleep -Milliseconds 250;$app.Refresh()
        if($app.MainWindowHandle -ne 0){
            $window=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
            $texts=$window.FindAll([Windows.Automation.TreeScope]::Descendants,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Text)))
            $dialogVerified=@($texts|Where-Object {$_.Current.Name -eq 'This Codex home is already signed in with ChatGPT. No new login was started.'}).Count -gt 0
            $sameHome=@($texts|Where-Object {$_.Current.Name -eq $session.testHome}).Count -gt 0
        }
    }until($dialogVerified -or $app.HasExited -or [DateTime]::UtcNow -gt $deadline)
}finally{if(!$app.HasExited){$null=$app.CloseMainWindow();if(!$app.WaitForExit(5000)){$app.Kill()}}}
if(!$dialogVerified -or !$sameHome){throw 'Installed native same-home authentication was not verified'}
$modelVerified=$false;$modelExit=$null
if($ModelTask){
    $taskRoot=Join-Path $env:LOCALAPPDATA ('COG-Validation-Tasks/'+[Guid]::NewGuid().ToString('N'));New-Item -ItemType Directory -Path $taskRoot|Out-Null
    $settings.WorkingDirectory=$taskRoot
    $settings.UseMxcSandbox=$true
    if([Cog.WorkspacePermissions]::VerifyMxc($settings,[Threading.CancellationToken]::None).GetAwaiter().GetResult() -ne [Cog.WorkspaceProbeOutcome]::Verified){throw 'Installed MXC workspace verification failed'}
    $prompt='Create a file named COG-ONBOARDING.txt in the current folder containing exactly COG onboarding task succeeded followed by one LF newline. Do not read other folders, use the network, change other files or escalate permissions. Report completion.'
    $info=[Cog.Processes]::Codex($settings,$false,[string[]]@('-c','cli_auth_credentials_store="file"','exec','--sandbox','workspace-write','--skip-git-repo-check','--color','never','--cd',$taskRoot,$prompt))
    $result=[Cog.Processes]::Run($info,180,[Threading.CancellationToken]::None).GetAwaiter().GetResult()
    $modelExit=$result.ExitCode
    $taskFile=Join-Path $taskRoot 'COG-ONBOARDING.txt'
    $modelVerified=$result.ExitCode -eq 0 -and (Test-Path -LiteralPath $taskFile) -and [IO.File]::ReadAllText($taskFile) -ceq "COG onboarding task succeeded`n"
    # Raw model output is deliberately not persisted or printed.
}
$settings.CodexHome=$originalHome
$original=[Cog.AuthStatus]::Parse([Cog.Processes]::Run([Cog.Processes]::Codex($settings,$false,[string[]]@('login','status')),15,[Threading.CancellationToken]::None).GetAwaiter().GetResult())
$unchanged=@($installation.baseline|Where-Object {(Test-Path -LiteralPath $_.path) -ne $_.exists -or ($_.exists -and (Get-FileHash -LiteralPath $_.path).Hash -ne $_.hash)}).Count -eq 0
$report=[ordered]@{dateUtc=[DateTime]::UtcNow.ToString('O');version='2.0.0';humanBrowserAuthorization=[ordered]@{status='USER-CONFIRMED';scope='Prior v1.1.0 native device authorization; retained acceptance home. No fresh v2 human authorization is claimed.'};nativeAuthentication=[ordered]@{status='AUTOMATED-VERIFIED';sameHomeVerified=$sameHome;credentialStore='file';cliState=$auth.State.ToString();statusExitCode=$status.ExitCode;nativeDialogVerified=$dialogVerified;state='AlreadyAuthenticated'};onboarding=[ordered]@{independentBeginnerTest=$false;simulatedJourney=$true;liveModelTaskObserved=$modelVerified;modelExitCode=$modelExit};preservation=[ordered]@{existingCredentialsSettingsVaultInstallationUnchanged=$unchanged;originalHomeStillAuthenticated=($original.State -eq [Cog.AuthState]::ChatGpt);credentialsCopied=$false;credentialsMoved=$false;logoutPerformed=$false;existingBrowserProfileUsed=$false}}
$report|ConvertTo-Json -Depth 6|Set-Content docs/verification/guardian-auth-acceptance.json
$report|ConvertTo-Json -Depth 6
if(!$unchanged -or $original.State -ne [Cog.AuthState]::ChatGpt -or ($ModelTask -and !$modelVerified)){throw 'Acceptance or preservation verification failed.'}
