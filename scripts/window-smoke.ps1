param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Report,
    [string]$CaptureDirectory,
    [switch]$MachinePath,
    [switch]$FirstStart,
    [string]$PackageCache,
    [switch]$CheckUpdates,
    [switch]$ExerciseLaunch
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
if(!('CogTestWindow' -as [type])){
    Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class CogTestWindow {
      [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
      [DllImport("user32.dll")] public static extern IntPtr GetLastActivePopup(IntPtr hwnd);
      [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr hwnd,int id);
      [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
      [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    }'
}
$checks=[System.Collections.Generic.List[object]]::new()
function Test-CogResult([string]$name,[bool]$ok){
    $checks.Add([pscustomobject]@{name=$name;passed=$ok})
    Write-Host "$ok  $name"
    if(!$ok){ throw $name }
}
function Wait-CogEvent([scriptblock]$condition,[int]$seconds=35){
    $deadline=[datetime]::UtcNow.AddSeconds($seconds)
    do{
        Start-Sleep -Milliseconds 140
        if($app.HasExited){throw "COG exited with $($app.ExitCode)."}
        $result=& $condition
        if($result){ return $result }
    }while([datetime]::UtcNow -lt $deadline)
    Save-CogView 'timeout'
    throw "COG window check timed out at $($condition.ToString())"
}
function Get-CogElement([string]$id){
    $window.FindFirst([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$id))
}
function Get-CogText([string]$id){
    $element=Get-CogElement $id
    if($null -eq $element){return ''}
    if($element.Current.ControlType -eq [Windows.Automation.ControlType]::Edit){
        return $element.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
    }
    return $element.Current.Name
}
function Select-CogPage([int]$index){
    $nav=Wait-CogEvent { Get-CogElement "Nav$index" }
    $selector=$nav.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
    foreach($attempt in 1..3){
        $selector.Select()
        Start-Sleep -Milliseconds 250
        if($selector.Current.IsSelected){return}
    }
    throw "COG navigation failed on page $index"
}
function Invoke-CogButton([string]$id){
    $button=Wait-CogEvent {Get-CogElement $id}
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Save-CogView([string]$name){
    if(!$CaptureDirectory){return}
    $null=New-Item -ItemType Directory -Force -Path $CaptureDirectory
    $rect=$window.Current.BoundingRectangle
    $bitmap=[Drawing.Bitmap]::new([int]$rect.Width,[int]$rect.Height)
    $graphics=[Drawing.Graphics]::FromImage($bitmap)
    try{
        $dc=$graphics.GetHdc()
        try{$ok=[CogTestWindow]::PrintWindow($handle,$dc,2)}finally{$graphics.ReleaseHdc($dc)}
        if(!$ok){throw 'Window capture failed'}
        $bitmap.Save((Join-Path $CaptureDirectory ($name+'.png')),[Drawing.Imaging.ImageFormat]::Png)
    }finally{$graphics.Dispose();$bitmap.Dispose()}
}
$source=(Resolve-Path -LiteralPath $Exe).Path
if((Get-Item -LiteralPath $source).VersionInfo.FileMajorPart -ne 3){throw 'Run against COG 3.'}
$root=Join-Path ([IO.Path]::GetTempPath()) ('COG-window-'+[guid]::NewGuid().ToString('N'))
$profileDir=New-Item -ItemType Directory -Path (Join-Path $root 'profile') -Force
$homeDir=New-Item -ItemType Directory -Path (Join-Path $root 'empty-home') -Force
$project=New-Item -ItemType Directory -Path (Join-Path $root 'Orion München') -Force
if(!$FirstStart){
    @{WorkingDirectory=$project.FullName;CodexHome=$homeDir.FullName;DarkTheme=$true;ExpertMode=$false;PollSeconds=90} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $profileDir 'settings.json')
}elseif($PackageCache){
    $to=New-Item -ItemType Directory -Path (Join-Path $profileDir 'downloads')
    Get-ChildItem -LiteralPath $PackageCache -File|Where-Object {$_.Name -match '^[a-f0-9]{64,128}\.(tgz|package)$'}|ForEach-Object {Copy-Item -LiteralPath $_.FullName -Destination $to.FullName}
}
$info=[Diagnostics.ProcessStartInfo]::new($source)
$info.UseShellExecute=$false
$info.WorkingDirectory=$project.FullName
$info.ArgumentList.Add('--profile');$info.ArgumentList.Add($profileDir.FullName)
$info.Environment['CODEX_HOME']=$homeDir.FullName
foreach($name in 'OPENAI_API_KEY','CODEX_API_KEY','CODEX_ACCESS_TOKEN'){$null=$info.Environment.Remove($name)}
if($MachinePath){$info.Environment['PATH']=[Environment]::GetEnvironmentVariable('PATH','Machine')}
if($FirstStart){
    $info.ArgumentList.Add('--private-tools')
    $info.Environment['PATH']=[Environment]::SystemDirectory
    foreach($name in 'NPM_CONFIG_PREFIX','NODE_PATH','CODEX_PATH','JAVA_HOME','RUSTUP_HOME','ANDROID_HOME','ANDROID_SDK_ROOT','CARGO_HOME'){$null=$info.Environment.Remove($name)}
}
$before=@(Get-Process codex -ErrorAction SilentlyContinue|ForEach-Object {"$($_.Id)-$($_.StartTime.Ticks)"})
$watch=[Diagnostics.Stopwatch]::StartNew()
$app=[Diagnostics.Process]::Start($info)
try {
    $handle=Wait-CogEvent { $app.Refresh(); if($app.MainWindowHandle -ne 0){$app.MainWindowHandle} }
    $firstPaint=$watch.ElapsedMilliseconds
    $window=[Windows.Automation.AutomationElement]::FromHandle($handle)
    Test-CogResult 'Native main window is responsive' ($app.Responding -and $window.Current.Name.StartsWith('COG 3.0'))
    if($FirstStart){
        $null=Wait-CogEvent { (Get-CogText 'Operation') -match 'Local checks complete' } 60
        Test-CogResult 'Empty private profile opens usable Installation Center' ((Get-CogElement 'CompleteSetup').Current.IsEnabled)
        Save-CogView 'first-start'
        Invoke-CogButton 'CompleteSetup'
        $null=Wait-CogEvent { (Get-CogElement 'ApproveSetup').Current.IsEnabled } 125
        $plan=Get-CogText 'PlanText'
        Test-CogResult 'Plan contains only private Codex, Node and ACP packages' ($plan.Contains((Join-Path $profileDir 'runtimes')) -and $plan.Contains('Codex ACP') -and $plan.Contains('Node.js') -and $plan.Contains('OpenAI releases') -and !$plan.Contains('WinGet') -and [regex]::Matches($plan,'→ ').Count -eq 3)
        Save-CogView 'plan'
        Invoke-CogButton 'ApproveSetup'
        $null=Wait-CogEvent { (Get-CogText 'Operation') -match 'Verified 3 component' } 600
        Test-CogResult 'One approved plan installs and validates real packages on a restricted PATH' ($app.Responding -and [IO.File]::Exists((Join-Path $profileDir 'state\installation.dpapi')))
        Save-CogView 'installed'
        Select-CogPage 15
        $null=Wait-CogEvent { (Get-CogElement 'TestAcp').Current.IsEnabled }
        Invoke-CogButton 'TestAcp'
        $null=Wait-CogEvent { (Get-CogText 'Result') -match 'protocol 1' } 60
        Test-CogResult 'ACP negotiates without a signed-in profile' ((Get-CogText 'Result') -match 'session/list')
        Save-CogView 'acp'
        Select-CogPage 0
        (Get-CogElement 'WorkingPath').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($project.FullName)
    }
    $null=Wait-CogEvent { Get-CogElement 'TerminalButton' }
    Test-CogResult 'Home available during asynchronous checks' ((Get-CogElement 'TerminalButton').Current.IsEnabled)
    $null=Wait-CogEvent { (Get-CogText 'ReadyLabel') -eq 'CODEX CLI READY' }
    $ready=$watch.ElapsedMilliseconds
    Test-CogResult 'Automatic Codex readiness' ($FirstStart -or $ready -lt 25000)
    $null=Wait-CogEvent { (Get-CogText 'CheckedText') -like 'Checked *' } 55
    Save-CogView 'home'
    Select-CogPage 1
    $null=Wait-CogEvent { (Get-CogText 'CommandLine') -match 'workspace-write' }
    Test-CogResult 'Default command requests workspace write and human approvals' ((Get-CogText 'CommandLine') -match 'on-request')
    Save-CogView 'simple'
    Select-CogPage 0
    Invoke-CogButton 'TerminalButton'
    $dialog=Wait-CogEvent { $popup=[CogTestWindow]::GetLastActivePopup($handle); if($popup -ne $handle -and $popup -ne 0){$popup} }
    $confirmation=[Windows.Automation.AutomationElement]::FromHandle($dialog)
    Test-CogResult 'Launch reaches explicit confirmation instead of the v2 blocking error' ($confirmation.Current.ProcessId -eq $app.Id -and $confirmation.Current.Name -eq 'COG — confirm action')
    $null=[CogTestWindow]::PostMessage([CogTestWindow]::GetDlgItem($dialog,7),0xF5,0,0)
    $null=Wait-CogEvent { $window.Current.IsEnabled }
    Test-CogResult 'Declining confirmation returns to a responsive window' ($app.Responding)
    (Get-CogElement 'Expert').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Select-CogPage 12
    Test-CogResult 'Codex field populated by a verified public launcher' ((Get-CogText 'CodexPathBox') -match 'codex\.(ps1|cmd|js|exe)$')
    if($FirstStart){
        Test-CogResult 'Managed CLI works without PowerShell 7' (!(Get-CogText 'PowerShellPathBox') -and (Get-CogText 'CodexPathBox').StartsWith($profileDir.FullName))
    }else{
        Test-CogResult 'PowerShell field resolves the real executable' ((Get-CogText 'PowerShellPathBox') -match '\\pwsh.exe$' -and (Get-CogText 'PowerShellPathBox') -notlike '*AppData\Local\Microsoft\WindowsApps\*')
    }
    $null=Wait-CogEvent { (Get-CogText 'BrowserName') -match 'Microsoft Edge' }
    Test-CogResult 'Microsoft Edge is labeled correctly' $true
    Save-CogView 'settings'
    Select-CogPage 1
    Save-CogView 'expert'
    if($ExerciseLaunch){
        (Get-CogElement 'NoDaemon').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
        $null=Wait-CogEvent { (Get-CogText 'CommandLine') -match '--no-daemon' }
        Select-CogPage 0
        Invoke-CogButton 'TerminalButton'
        $dialog=Wait-CogEvent { $popup=[CogTestWindow]::GetLastActivePopup($handle); if($popup -ne $handle -and $popup -ne 0){$popup} }
        $confirmation=[Windows.Automation.AutomationElement]::FromHandle($dialog)
        Test-CogResult 'Second approval is scoped to this test window' ($confirmation.Current.ProcessId -eq $app.Id -and $confirmation.Current.Name -eq 'COG — confirm action')
        $null=[CogTestWindow]::PostMessage([CogTestWindow]::GetDlgItem($dialog,6),0xF5,0,0)
        $testCli=Wait-CogEvent {
            Get-CimInstance Win32_Process -Filter "Name='codex.exe' AND CommandLine LIKE '%$($root.Split('\')[-1])%'" |
                Where-Object { $_.CommandLine.Contains($project.FullName) -and $_.CommandLine.Contains('--no-daemon') } |
                Select-Object -First 1
        } 15
        $launched=Get-Process -Id $testCli.ProcessId
        Start-Sleep -Milliseconds 2800
        Test-CogResult 'Official interactive CLI stays running with approved arguments and Unicode project' (!$launched.HasExited -and $testCli.CommandLine.Contains('workspace-write') -and $testCli.CommandLine.Contains('on-request'))
        Test-CogResult 'COG stays responsive alongside the independent console' ($app.Responding -and $window.Current.IsEnabled)
        $exitInfo=[Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME 'pwsh.exe'))
        $exitInfo.CreateNoWindow=$true
        $exitInfo.UseShellExecute=$false
        foreach($arg in @('-NoProfile','-File',(Join-Path $PSScriptRoot 'exit-test-console.ps1'),$launched.Id,$app.Id,$project.FullName)){
            $exitInfo.ArgumentList.Add([string]$arg)
        }
        $exitTest=[Diagnostics.Process]::Start($exitInfo)
        $null=$exitTest.WaitForExit(15000)
        if(!$exitTest.HasExited -or $exitTest.ExitCode -ne 0){throw "Isolated keyboard helper $($exitTest.ExitCode)"}
        Test-CogResult 'Only the disposable CLI exits on normal keyboard input' ($launched.WaitForExit(25000))
        $exitTest.Dispose()
        $launched.Dispose()
    }
    Select-CogPage 2
    Invoke-CogButton 'RefreshSessions'
    $null=Wait-CogEvent { (Get-CogText 'SessionNote') -match 'No saved sessions' }
    Test-CogResult 'Session metadata request succeeds on a clean home' $true
    Save-CogView 'sessions'
    if($CheckUpdates){
        Select-CogPage 4
        Invoke-CogButton 'UpdateChecker'
        $null=Wait-CogEvent { (Get-CogText 'LatestText') -match 'Latest release|Could not verify' }
        Test-CogResult 'Official stable release and timestamp displayed' ((Get-CogText 'LatestText') -match 'Latest release.*\d+\.\d+\.\d+.*UTC')
        $null=Wait-CogEvent { (Get-CogText 'UpdateCommand') -match 'install -g @openai/codex@latest' }
        Test-CogResult 'Global npm channel was revalidated before offering its command' ((Get-CogElement 'CopyUpdate').Current.IsEnabled)
        if($before.Count -gt 0){
            Test-CogResult 'Existing CLI processes block the updater' (!(Get-CogElement 'RunUpdate').Current.IsEnabled -and (Get-CogText 'UpdateReason') -match 'idle')
        }
        Save-CogView 'updates'
    }
    Select-CogPage 8
    $null=Wait-CogEvent { (Get-CogText 'CpuMetric') -match '%' }
    Test-CogResult 'Guardian obtains resource readings' ((Get-CogText 'RamMetric') -match 'GB')
    Save-CogView 'guardian'
    Select-CogPage 6
    $null=Wait-CogEvent { (Get-CogText 'RegistryText') -match 'Universal' }
    Test-CogResult 'Missing optional registries are displayed' ((Get-CogText 'RegistryText') -match 'absent')
    Save-CogView 'instruments'
    Select-CogPage 12
    (Get-CogElement 'ThemeChoice').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    Select-CogPage 0
    Save-CogView 'light'
    $null=[CogTestWindow]::SetWindowPos($handle,0,0,0,905,630,6)
    Start-Sleep -Milliseconds 450
    Save-CogView 'compact'
    Test-CogResult 'Window remains responsive after resize' ($app.Responding)
    $after=@(Get-Process codex -ErrorAction SilentlyContinue|ForEach-Object {"$($_.Id)-$($_.StartTime.Ticks)"})
    Test-CogResult 'Existing Codex processes preserved during window checks' (@($before|Where-Object {$_ -notin $after}).Count -eq 0)
}
finally {
    if(!$app.HasExited){$null=$app.CloseMainWindow();$null=$app.WaitForExit(6000)}
    $checks.Add([pscustomobject]@{name='Test profile closes normally';passed=$app.HasExited})
    $clean=$app.HasExited -and $app.ExitCode -eq 0
    $app.Dispose()
    $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent ([IO.Path]::GetFullPath($Report)))
    [pscustomobject]@{dateUtc=[datetime]::UtcNow.ToString('o');machinePath=[bool]$MachinePath;isolatedFirstStart=[bool]$FirstStart;cachedDownloads=[bool]$PackageCache;windowMs=$firstPaint;cliReadyMs=$ready;checks=$checks} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $Report
}
if(!$clean){throw 'COG did not exit normally.'}
