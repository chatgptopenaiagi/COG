param([ValidateSet('Start','Status')][string]$Action='Status')
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
Add-Type -Path (Join-Path (Get-Location) 'artifacts/publish/COG.Core.dll')
$acceptance=Get-Content -LiteralPath (Join-Path ([Cog.LocalData]::Root) 'acceptance-state.json') -Raw|ConvertFrom-Json
$settings=[Cog.Settings]::Load()
$testHome=[IO.Path]::GetFullPath($acceptance.TestHome)
$originalHome=[IO.Path]::GetFullPath($settings.CodexHome)
if($testHome -eq $originalHome -or !(Test-Path -LiteralPath $testHome -PathType Container)){throw 'A distinct, existing isolated test home is required.'}
$settings.CodexHome=$testHome
$sessionFile=Join-Path (Get-Location) 'artifacts/mission03-session.json'
$evidenceFile=Join-Path (Get-Location) 'docs/verification/auth-acceptance.json'
$statusArguments=[string[]]@('-c','cli_auth_credentials_store="file"','login','status')
$result=[Cog.Processes]::Run([Cog.Processes]::Codex($settings,$false,$statusArguments),15,[Threading.CancellationToken]::None).GetAwaiter().GetResult()
$status=[Cog.AuthStatus]::Parse($result)
if($Action -eq 'Start'){
    if(Test-Path -LiteralPath $sessionFile){throw 'Mission 03 session already exists; inspect status before starting another authorization.'}
    if($status.State -ne [Cog.AuthState]::Unauthenticated){throw 'Isolated pre-login status was not unauthenticated; inspect before proceeding.'}
    $protectedPaths=@((Join-Path $originalHome 'auth.json'),(Join-Path $originalHome 'config.toml'),(Join-Path ([Cog.LocalData]::Root) 'settings.json'),(Join-Path ([Cog.LocalData]::Root) 'vault.dpapi'),(Join-Path $env:USERPROFILE 'Desktop/COG.lnk'),(Join-Path ([Environment]::GetFolderPath('Programs')) 'COG.lnk'))
    $installRoot=Join-Path $env:LOCALAPPDATA 'Programs/COG'
    $protectedPaths+=@(Get-ChildItem -LiteralPath $installRoot -Recurse -File|ForEach-Object FullName)
    $baseline=@($protectedPaths|ForEach-Object{[pscustomobject]@{path=$_;exists=(Test-Path -LiteralPath $_);hash=if(Test-Path -LiteralPath $_){(Get-FileHash -LiteralPath $_).Hash}else{$null}}})
    $browser=[Cog.Browser]::DeviceBrowser($settings,(Join-Path $acceptance.Root 'mission03'))
    $loginInfo=[Cog.Processes]::Codex($settings,$true,[string[]]@('-c','cli_auth_credentials_store="file"','login','--device-auth'))
    $login=[Diagnostics.Process]::Start($loginInfo)
    [Diagnostics.Process]::Start($browser).Dispose()
    [pscustomobject]@{startedUtc=[DateTime]::UtcNow.ToString('o');testHome=$testHome;originalHome=$originalHome;processId=$login.Id;baseline=$baseline}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $sessionFile
    Write-Output 'Official interactive login and separate Chromium window launched. Complete authorization in those windows.'
}
$session=if(Test-Path -LiteralPath $sessionFile){Get-Content -LiteralPath $sessionFile -Raw|ConvertFrom-Json}else{$null}
if($session -and $session.testHome -ne $testHome){throw 'Isolated test home changed; refusing mismatched verification.'}
$preserved=if($session){@($session.baseline|Where-Object{(Test-Path -LiteralPath $_.path) -ne $_.exists -or ($_.exists -and (Get-FileHash -LiteralPath $_.path).Hash -ne $_.hash)}).Count -eq 0}else{$null}
$verified=$status.State -eq [Cog.AuthState]::ChatGpt -and $result.ExitCode -eq 0 -and $Action -eq 'Status'
$evidence=[ordered]@{
    recordedUtc=[DateTime]::UtcNow.ToString('o')
    realWorldAcceptance=[ordered]@{status='USER-CONFIRMED';result='SUCCESSFUL';source='Mission 03 user statement: personally logged in through the COG Windows application and successfully used the software.'}
    isolatedHomeAuthentication=[ordered]@{status=if($verified){'AUTOMATED-VERIFIED'}else{'NOT YET VERIFIED'};mandatoryForRelease=$true;requirement='Committed docs/BUILD.md manual acceptance and docs/TEST-RESULTS.md release gate';initialObservation='Not logged in in a separate test environment; not a failure of the working COG session.';lastObservedState=$status.State.ToString();exitCode=$result.ExitCode;sameHomeVerified=[bool]($session -and $session.testHome -eq $testHome);credentialStore='file';procedure='Official codex login --device-auth; user-controlled browser authorization';verificationCommand='codex -c cli_auth_credentials_store="file" login status';liveModelRequestTested=$false}
    preservation=[ordered]@{originalFilesUnchanged=$preserved;existingCredentialsCopied=$false;existingCredentialsMoved=$false;logoutPerformed=$false;existingBrowserProfileUsed=$false;reinstalled=$false}
}
$evidence|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $evidenceFile
$evidence|ConvertTo-Json -Depth 6
if($session -and !$preserved){throw 'Protected files changed; investigate without restoring credentials.'}
