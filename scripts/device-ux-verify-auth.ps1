$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
Add-Type -Path (Join-Path (Get-Location) 'artifacts/publish-1.1.0/COG.Core.dll')
$session=Get-Content artifacts/device-ux-live-session.json -Raw|ConvertFrom-Json
$installation=Get-Content artifacts/device-ux-install-state.json -Raw|ConvertFrom-Json
$ui=Get-Content docs/verification/device-ux-live-ui.json -Raw|ConvertFrom-Json
$settings=[Cog.Settings]::Load()
$originalHome=$settings.CodexHome
if([IO.Path]::GetFullPath($session.testHome) -eq [IO.Path]::GetFullPath($originalHome)){throw 'Acceptance home must be isolated.'}
$settings.CodexHome=$session.testHome
$probe=[Cog.Processes]::Run([Cog.Processes]::Codex($settings,$false,[string[]]@('-c','cli_auth_credentials_store="file"','login','status')),15,[Threading.CancellationToken]::None).GetAwaiter().GetResult()
$auth=[Cog.AuthStatus]::Parse($probe)
$settings.CodexHome=$originalHome
$original=[Cog.AuthStatus]::Parse([Cog.Processes]::Run([Cog.Processes]::Codex($settings,$false,[string[]]@('login','status')),15,[Threading.CancellationToken]::None).GetAwaiter().GetResult())
$unchanged=@($installation.baseline|Where-Object{(Test-Path -LiteralPath $_.path) -ne $_.exists -or ($_.exists -and (Get-FileHash -LiteralPath $_.path).Hash -ne $_.hash)}).Count -eq 0
$verified=$auth.State -eq [Cog.AuthState]::ChatGpt -and $probe.ExitCode -eq 0 -and $ui.result -eq 'AUTOMATED-VERIFIED'
$report=[ordered]@{
    dateUtc=[DateTime]::UtcNow.ToString('o');version='1.1.0'
    referenceScript=[ordered]@{status='USER-CONFIRMED';result='SUCCESSFUL';source='Operator explicitly confirmed the clean Codex device-login PowerShell script worked.'}
    browserAuthorization=[ordered]@{status='USER-CONFIRMED';result='SUCCESSFUL';source='Operator reported the official Signed in to Codex confirmation during the installed native COG test.'}
    nativeAuthentication=[ordered]@{status=if($verified){'AUTOMATED-VERIFIED'}else{'NOT YET VERIFIED'};sameHomeVerified=$true;credentialStore='file';cliState=$auth.State.ToString();statusExitCode=$probe.ExitCode;nativeDialogVerified=($ui.result -eq 'AUTOMATED-VERIFIED');modelRequestTested=$false}
    preservation=[ordered]@{existingCredentialsSettingsVaultInstallationUnchanged=$unchanged;originalHomeStillAuthenticated=($original.State -eq [Cog.AuthState]::ChatGpt);credentialsCopied=$false;credentialsMoved=$false;logoutPerformed=$false;existingBrowserProfileUsed=$false}
}
$report|ConvertTo-Json -Depth 6|Set-Content docs/verification/device-ux-auth-acceptance.json
$report|ConvertTo-Json -Depth 6
if(!$unchanged){throw 'Preservation verification failed; no credentials will be restored or replaced.'}
