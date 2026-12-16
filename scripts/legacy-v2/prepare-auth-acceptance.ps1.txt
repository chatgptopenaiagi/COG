$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
Add-Type -Path (Join-Path (Get-Location) 'artifacts\publish\COG.Core.dll')
$statePath=Join-Path ([Cog.LocalData]::Root) 'acceptance-state.json'
if(Test-Path -LiteralPath $statePath){throw 'Acceptance state already exists. Resume it instead of creating another login.'}
$settings=[Cog.Settings]::Load()
$originalHome=$settings.CodexHome
$stateRoot=Join-Path $env:LOCALAPPDATA ('COG-Acceptance\'+[Guid]::NewGuid().ToString('N'))
[Cog.LocalData]::SecureDirectory($stateRoot)
$testHome=Join-Path $stateRoot 'codex-home'
[Cog.LocalData]::SecureDirectory($testHome)
$originalFiles=@{}
foreach($name in @('auth.json','config.toml')){
    $path=Join-Path $originalHome $name
    $originalFiles[$path]=if(Test-Path -LiteralPath $path){(Get-FileHash -LiteralPath $path).Hash}else{$null}
}
$settingsPath=Join-Path ([Cog.LocalData]::Root) 'settings.json'
$hadSettings=Test-Path -LiteralPath $settingsPath
if($hadSettings){Copy-Item -LiteralPath $settingsPath -Destination (Join-Path $stateRoot 'original-settings.json')}
$shells=[Cog.Discovery]::PowerShell($settings.PowerShellPath).GetAwaiter().GetResult()
$settings.PowerShellPath=($shells|Where-Object Eligible|Select-Object -First 1).Path
$codexes=[Cog.Discovery]::Codex($settings).GetAwaiter().GetResult()
$settings.CodexPath=($codexes|Where-Object Eligible|Select-Object -First 1).Path
$settings.BrowserPath=Join-Path $env:LOCALAPPDATA 'Chromium\Application\chrome.exe'
if(![Cog.Browser]::IsChromium($settings.BrowserPath)){throw 'Expected installed Ungoogled Chromium was not verified'}
$settings.UngoogledConfirmed=$true
$settings.CodexHome=$testHome
$settings.WorkingDirectory=(Get-Location).Path
$settings.PollSeconds=30
$state=[pscustomobject]@{CreatedUtc=[DateTime]::UtcNow.ToString('o');Root=$stateRoot;TestHome=$testHome;OriginalHome=$originalHome;HadSettings=$hadSettings;OriginalFiles=$originalFiles;Stage='Prepared'}
[Cog.LocalData]::SecureDirectory([Cog.LocalData]::Root)
$state|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $statePath
$app=Get-Process COG -ErrorAction SilentlyContinue
if($app){$null=$app.CloseMainWindow();if(!$app.WaitForExit(5000)){throw 'COG did not close gracefully'}}
$settings.Save()
$status=[Cog.Processes]::Run([Cog.Processes]::Codex($settings,$false,[string[]]@('login','status')),15,[Threading.CancellationToken]::None).GetAwaiter().GetResult()
if([Cog.AuthStatus]::Parse($status).State -ne [Cog.AuthState]::Unauthenticated){throw 'Fresh test home did not report unauthenticated'}
$process=Start-Process -FilePath (Join-Path $env:LOCALAPPDATA 'Programs\COG\COG.exe') -PassThru
[pscustomobject]@{TestHome=$testHome;InitialStatus='Unauthenticated';CogProcessId=$process.Id;OriginalCredentialCopiesCreated=$false}|ConvertTo-Json
