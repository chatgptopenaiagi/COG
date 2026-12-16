param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Report,
    [string]$CaptureDirectory,
    [switch]$MachinePath,
    [switch]$FirstStart,
    [switch]$Programming,
    [switch]$StandardRights,
    [string]$PackageCache,
    [switch]$CheckUpdates,
    [switch]$CheckNotices,
    [switch]$ExerciseLaunch
)
$ErrorActionPreference='Stop'
if($Programming -and !$FirstStart){throw 'Use the programming test only after private first-start setup.'}
if($StandardRights){
    if(!$FirstStart){throw 'Use StandardRights only on a fresh isolated first start.'}
    if(!('CogRestrictedTest' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'TestRestricted.cs')}
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
if(!('CogTestWindow' -as [type])){
    Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class CogTestWindow {
      [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
      [DllImport("user32.dll")] public static extern IntPtr GetLastActivePopup(IntPtr hwnd);
      [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr hwnd,int id);
      [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
      [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr hwnd);
      [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
      public static bool Owns(IntPtr hwnd,int processId) {
          uint owner;
          return hwnd!=IntPtr.Zero && GetWindowThreadProcessId(hwnd,out owner)!=0 && owner==processId;
      }
      [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
      [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern bool SetWindowText(IntPtr hwnd,string label);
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
function Get-CogModal {
    # The desktop's UI Automation children can omit an owned message box.
    # Inspect the popup belonging to this specific disposable process instead.
    if($app.HasExited -or ![CogTestWindow]::Owns($handle,$app.Id)){return}
    $target=[CogTestWindow]::GetLastActivePopup($handle)
    if($target -eq $handle -or ![CogTestWindow]::Owns($target,$app.Id) -or
        ![CogTestWindow]::IsWindowVisible($target) -or ![CogTestWindow]::IsWindowEnabled($target)){return}
    $element=[Windows.Automation.AutomationElement]::FromHandle($target)
    if($element.Current.ProcessId -ne $app.Id -or $element.Current.ClassName -ne '#32770'){return}
    $body=$element.FindAll([Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition) |
        Where-Object {$_.Current.AutomationId -eq '65535' -or $_.Current.ControlType -eq [Windows.Automation.ControlType]::Text} |
        ForEach-Object {$_.Current.Name}
    return [pscustomobject]@{ Handle=$target; Title=$element.Current.Name; Text=$body -join ' ' }
}
function Answer-CogLaunch([switch]$Approve){
    $modal=Wait-CogEvent { Get-CogModal } 55
    if($modal.Title -ne 'COG — confirm action'){
        $reason=switch -Regex ($modal.Text){
            'Version timed out' {'version probe timeout';break}
            'Help timed out' {'help probe timeout';break}
            'no longer responds|could not recheck|did not answer|could not verify the selected' {'launcher revalidation failed';break}
            'selected.*changed|selection changed' {'selection changed';break}
            'Could not verify these launch options' {'invalid launch plan';break}
            'Could not start Codex' {'launch preparation failed';break}
            default {'unexpected dialog'}
        }
        Test-CogResult "Launch reached an error dialog ($reason)" $false
    }
    $label=if($Approve){'Second approval is scoped to this test window'}else{'Launch reaches explicit confirmation instead of the v2 blocking error'}
    $target=$modal.Handle
    $button=[CogTestWindow]::GetDlgItem($target, $(if($Approve){6}else{7}))
    foreach($part in @('Open Codex CLI in a separate terminal?', $project.FullName, 'workspace-write', 'on-request', $(if($Approve){'--no-daemon'}))){
        if($part -and !$modal.Text.Contains($part)){
            $item=if($part -eq $project.FullName){'temporary project'}else{$part}
            Test-CogResult "Launch confirmation did not show $item (length $($modal.Text.Length))" $false
        }
    }
    Test-CogResult $label (!$app.HasExited -and
        [CogTestWindow]::GetLastActivePopup($handle) -eq $target -and [CogTestWindow]::Owns($target,$app.Id) -and
        [CogTestWindow]::Owns($button,$app.Id) -and [CogTestWindow]::IsWindowEnabled($button))
    if(![CogTestWindow]::PostMessage($button,0xF5,0,0)){throw 'Could not send this test response.'}
    $null=Wait-CogEvent { [CogTestWindow]::IsWindowEnabled($handle) }
}
function Close-CogSmokeWindow {
    $grace=[Diagnostics.Stopwatch]::StartNew()
    while(!$app.HasExited -and $grace.Elapsed.TotalSeconds -lt 30){
        try {
            $app.Refresh()
            if(!$handle){$handle=$app.MainWindowHandle}
            if([CogTestWindow]::Owns($handle,$app.Id)){
                $modal=Get-CogModal
                if($modal -and $modal.Title -eq 'COG — confirm action'){
                    $no=[CogTestWindow]::GetDlgItem($modal.Handle,7)
                    if([CogTestWindow]::Owns($no,$app.Id)){$null=[CogTestWindow]::PostMessage($no,0xF5,0,0)}
                }elseif($modal -and $modal.Title -eq 'COG' -and [CogTestWindow]::Owns($modal.Handle,$app.Id)){
                    $null=[CogTestWindow]::PostMessage($modal.Handle,0x10,0,0)
                }elseif([CogTestWindow]::IsWindowEnabled($handle)){
                    $null=[CogTestWindow]::PostMessage($handle,0x10,0,0)
                }
            }
        }catch [Windows.Automation.ElementNotAvailableException] { }
        if($app.WaitForExit(550)){break}
    }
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
function Select-CogSection([string]$id){
    $item=Wait-CogEvent { Get-CogElement $id }
    $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 190
}
function Select-CogGoal([string]$label){
    $selector=Wait-CogEvent { Get-CogElement 'Goal' }
    $popup=$selector.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
    $popup.Expand()
    try {
        $type=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::ListItem)
        $entry=Wait-CogEvent {
            $selector.FindAll([Windows.Automation.TreeScope]::Descendants,$type) | Where-Object {$_.Current.Name -eq $label} | Select-Object -First 1
        } 10
        $entry.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    } finally {
        if($popup.Current.ExpandCollapseState -eq 'Expanded'){$popup.Collapse()}
    }
}
function Test-CogProgramming {
    Select-CogPage 6
    $null=Wait-CogEvent { (Get-CogText 'ScanStatus') -match '\d+ records.*locations' } 100
    Select-CogGoal 'Python applications'
    $null=Wait-CogEvent { (Get-CogText 'GoalSummary') -like '2 required tools*' }
    Test-CogResult 'Programming goal identifies both missing Python tools' ((Get-CogElement 'Prepare').Current.IsEnabled)
    Invoke-CogButton 'Prepare'
    $null=Wait-CogEvent { (Get-CogText 'ReviewTitle') -eq 'Review proposed changes' } 90
    $proposal=Get-CogText 'ActionPreview'
    Test-CogResult 'Goal routes both requirements to one private installation' ($proposal -match 'Python' -and $proposal -notmatch 'WinGet|Build Tools|Node\.js|Git')
    Invoke-CogButton 'ReviewAccept'
    $null=Wait-CogEvent { (Get-CogElement 'ApproveSetup').Current.IsEnabled } 125
    $plan=Get-CogText 'PlanText'
    Test-CogResult 'Only the reviewed Python publisher archive is proposed' ($plan.Contains((Join-Path $profileDir 'runtimes')) -and
        $plan.Contains('Python Software Foundation') -and $plan.Contains('SHA-256') -and !$plan.Contains('WinGet') -and
        [regex]::Matches($plan,'→ ').Count -eq 1 -and (Get-CogText 'PlanTotals') -match 'Estimated workspace')
    Save-CogView 'python-plan'
    Invoke-CogButton 'ApproveSetup'
    $null=Wait-CogEvent {
        $operation=Get-CogText 'Operation'
        if($operation -match 'failed|rejected|could not|unavailable|cancelled|aborted|preserved|recovery required|interrupted'){throw $operation}
        (Get-CogText 'ReviewTitle') -eq 'Review verification' -and (Get-CogElement 'ReviewAccept').Current.IsEnabled
    } 450
    $scope=Get-CogText 'ActionPreview'
    Test-CogResult 'Post-install checks target only the new private Python and pip' ($scope.Contains((Join-Path $profileDir 'runtimes\Python')) -and
        $scope.Contains('Python interpreter') -and $scope.Contains('pip') -and !$scope.Contains('Codex'))
    Invoke-CogButton 'ReviewAccept'
    $null=Wait-CogEvent { (Get-CogText 'ScanStatus') -match 'checks passed' } 100
    $outcome=Get-CogText 'Results'
    Test-CogResult 'Python workload and pip diagnostic pass in the GUI' ((Get-CogText 'ScanStatus') -match '2 of 2' -and
        $outcome -match 'Python interpreter\s+Verified' -and $outcome -match 'pip\s+Verified')
    Save-CogView 'python-results'
    Select-CogSection 'ProfilesTab'
    Invoke-CogButton 'ActivateProfile'
    $null=Wait-CogEvent { (Get-CogText 'ScanStatus') -like 'Activated for launches*' }
    Test-CogResult 'Activation uses only the private runtime and Scripts folder' ((Get-CogText 'ActivationText').Contains((Join-Path $profileDir 'runtimes\Python')) -and
        (Get-CogText 'ActivationText') -match '\\Scripts')
    Select-CogSection 'OverviewTab'
    Select-CogGoal 'Codex Basic'
    Select-CogPage 0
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
$app=if($StandardRights){[CogRestrictedTest]::Start($info)}else{[Diagnostics.Process]::Start($info)}
try {
    $handle=Wait-CogEvent { $app.Refresh(); if($app.MainWindowHandle -ne 0){$app.MainWindowHandle} }
    $firstPaint=$watch.ElapsedMilliseconds
    $window=[Windows.Automation.AutomationElement]::FromHandle($handle)
    Test-CogResult 'Native main window is responsive' ($app.Responding -and $window.Current.Name.StartsWith('COG 3.0'))
    $null=[CogTestWindow]::SetWindowText($handle,'COG 3.0 — Automated verification • Disposable profile • Please leave this window open')
    if($FirstStart){
        $null=Wait-CogEvent { (Get-CogText 'Operation') -match 'Local checks complete' } 60
        Test-CogResult 'Empty private profile opens usable Installation Center' ((Get-CogElement 'CompleteSetup').Current.IsEnabled)
        if($StandardRights){Test-CogResult 'Setup reports standard Windows access' ((Get-CogText 'MachineText') -match 'Standard access')}
        Save-CogView 'first-start'
        Invoke-CogButton 'CompleteSetup'
        $null=Wait-CogEvent { (Get-CogElement 'ApproveSetup').Current.IsEnabled } 125
        $plan=Get-CogText 'PlanText'
        Test-CogResult 'Plan contains only private Codex, Node and ACP packages' ($plan.Contains((Join-Path $profileDir 'runtimes')) -and $plan.Contains('Codex ACP') -and $plan.Contains('Node.js') -and $plan.Contains('OpenAI releases') -and !$plan.Contains('WinGet') -and [regex]::Matches($plan,'→ ').Count -eq 3)
        Save-CogView 'plan'
        Invoke-CogButton 'ApproveSetup'
        $progressSamples=[Collections.Generic.HashSet[string]]::new()
        $null=Wait-CogEvent {
            $operation=Get-CogText 'Operation'
            if($operation -match 'failed|rejected|could not|unavailable|cancelled|aborted|preserved|recovery required|interrupted'){throw $operation}
            if(!$PackageCache -and $operation -match 'Downloading' -and $progressSamples.Count -lt 3){
                $sample=Get-CogText 'TransferText'
                if($sample -match '^(\d.*?) bytes.*/s' -and (Get-CogElement 'StopButton').Current.IsEnabled -and $app.Responding){
                    $null=$progressSamples.Add($Matches[1])
                }
            }
            $operation -match 'Verified 3 component'
        } 1800
        if(!$PackageCache){
            Test-CogResult 'Transfer reports changing byte counts, speed and an enabled cancel action' ($progressSamples.Count -ge 2)
        }
        Test-CogResult 'One approved plan installs and validates real packages on a restricted PATH' ($app.Responding -and [IO.File]::Exists((Join-Path $profileDir 'state\installation.dpapi')))
        Save-CogView 'installed'
        Select-CogPage 15
        $null=Wait-CogEvent { (Get-CogElement 'TestAcp').Current.IsEnabled }
        Invoke-CogButton 'TestAcp'
        $null=Wait-CogEvent { (Get-CogText 'Result') -match 'protocol 1' } 60
        Test-CogResult 'ACP negotiates without a signed-in profile' ((Get-CogText 'Result') -match 'session/list')
        Save-CogView 'acp'
        Select-CogPage 0
        (Wait-CogEvent { Get-CogElement 'WorkingDirectory' }).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($project.FullName)
    }
    $null=Wait-CogEvent { Get-CogElement 'TerminalButton' }
    Test-CogResult 'Home available during asynchronous checks' ((Get-CogElement 'TerminalButton').Current.IsEnabled)
    $null=Wait-CogEvent { (Get-CogText 'ReadyLabel') -eq 'CODEX CLI READY' }
    $ready=$watch.ElapsedMilliseconds
    Test-CogResult 'Automatic Codex readiness' ($FirstStart -or $ready -lt 25000)
    $null=Wait-CogEvent { (Get-CogText 'CheckedText') -like 'Checked *' } 55
    Save-CogView 'home'
    if($Programming){Test-CogProgramming}
    Select-CogPage 1
    $null=Wait-CogEvent { (Get-CogText 'CommandLine') -match 'workspace-write' }
    Test-CogResult 'Default command requests workspace write and human approvals' ((Get-CogText 'CommandLine') -match 'on-request')
    if($Programming){
        Invoke-CogButton 'ShowExactCommand'
        $null=Wait-CogEvent { (Get-CogText 'TerminalPreview').Contains("Environment['PATH']") }
        Test-CogResult 'Exact launch command uses the selected Python through a child PATH' ((Get-CogText 'TerminalPreview').Contains((Join-Path $profileDir 'runtimes\Python')) -and
            (Get-CogText 'TerminalPreview').Contains($project.FullName))
    }
    Save-CogView 'simple'
    Select-CogPage 0
    Invoke-CogButton 'TerminalButton'
    Answer-CogLaunch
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
    if($CheckNotices){
        $expand=(Get-CogElement 'RuntimeNotices').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
        $expand.Expand()
        $null=Wait-CogEvent { (Get-CogText 'NoticeText') -match 'Microsoft\.WindowsDesktop\.App' }
        Test-CogResult 'Runtime notices readable inside this distribution' ((Get-CogText 'NoticeText') -match 'Microsoft\.NETCore\.App' -and (Get-CogText 'NoticeText') -match 'MIT License')
        $expand.Collapse()
    }
    Select-CogPage 1
    Save-CogView 'expert'
    if($ExerciseLaunch){
        (Get-CogElement 'NoDaemon').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
        $null=Wait-CogEvent { (Get-CogText 'CommandLine') -match '--no-daemon' }
        Select-CogPage 0
        Invoke-CogButton 'TerminalButton'
        Answer-CogLaunch -Approve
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
        $exiting=[Diagnostics.Stopwatch]::StartNew()
        foreach($attempt in 1..3){
            if($attempt -gt 1){
                if($launched.HasExited){break}
                $exitTest=[Diagnostics.Process]::Start($exitInfo)
            }
            try{
                if(!$exitTest.WaitForExit(60000)){throw 'Isolated keyboard helper timed out.'}
                $exitTestCode=$exitTest.ExitCode
                if($exitTest.ExitCode -ne 0){throw "Isolated console verification $($exitTest.ExitCode)"}
                if($launched.WaitForExit(25000)){break}
            }finally{$exitTest.Dispose()}
        }
        Write-Host "Normal exit observation $($exiting.ElapsedMilliseconds) ms"
        Test-CogResult 'Official welcome or sign-in UI appeared in the isolated console' ($exitTestCode -eq 0)
        Test-CogResult 'Only the disposable CLI exits on normal keyboard input' ($launched.HasExited)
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
    Test-CogResult 'Development dashboard can open independently' ((Get-CogElement 'Goal').Current.IsEnabled)
    if($Programming){
        Select-CogSection 'InventoryTab'
        Invoke-CogButton 'RunDiscovery'
        $null=Wait-CogEvent { (Get-CogElement 'RunDiscovery').Current.IsEnabled -and (Get-CogText 'ScanStatus') -match '\d+ records.*locations' } 100
        Select-CogSection 'OverviewTab'
    }
    $null=Wait-CogEvent { (Get-CogText 'ScanStatus') -match '\d+ records.*locations' } 100
    Test-CogResult 'Automatic bounded scan returns inventory and categories' ($app.Responding -and [int](Get-CogText 'CategoryCount') -gt 0)
    Save-CogView 'development'
    Select-CogSection 'InventoryTab'
    $search=Wait-CogEvent {Get-CogElement 'SearchTools'}
    $search.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Codex')
    $null=Wait-CogEvent { (Get-CogText 'Details') -match 'Codex' }
    Test-CogResult 'Inventory filter exposes a local Codex identity' ((Get-CogText 'Details') -match 'Identity')
    Save-CogView 'tools'
    Select-CogSection 'ProfilesTab'
    Test-CogResult 'Local profiles load for the current goal' ((Get-CogText 'RecipeSummary') -match 'Codex')
    Save-CogView 'profiles'
    Select-CogSection 'LabTab'
    Test-CogResult 'Lab offers a real workload for this computer' ((Get-CogText 'LabSummary') -match 'Codex')
    if($FirstStart){
        Invoke-CogButton 'RunWorkloads'
        $null=Wait-CogEvent { (Get-CogText 'ReviewTitle') -match 'Review verification' }
        $preview=Get-CogText 'ActionPreview'
        Test-CogResult 'Review targets only the newly installed private CLI' ($preview.Contains((Join-Path $profileDir 'runtimes\Codex')) -and !$preview.Contains('PowerShell') -and !$preview.Contains('Git'))
        Invoke-CogButton 'ReviewAccept'
        $null=Wait-CogEvent { (Get-CogText 'ScanStatus') -match 'checks passed' } 60
        Test-CogResult 'Private Codex workload verified through the GUI' ((Get-CogText 'Results') -match 'Verified')
    }
    Save-CogView 'lab'
    Select-CogSection 'IntegrationTab'
    Invoke-CogButton 'PreviewGuidance'
    $null=Wait-CogEvent { (Get-CogText 'InstructionText') -match 'AGENTS.md' }
    Test-CogResult 'Instruction preview leaves project untouched' (!(Test-Path -LiteralPath (Join-Path $project 'AGENTS.md')))
    Select-CogSection 'ReportsTab'
    Test-CogResult 'Report export reachable' ((Get-CogElement 'SaveReport').Current.IsEnabled)
    Save-CogView 'reports'
    (Get-CogElement 'LegacyInventory').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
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
    Close-CogSmokeWindow
    $clean=$app.HasExited -and $app.ExitCode -eq 0
    $checks.Add([pscustomobject]@{name='Test profile closes normally';passed=$clean})
    $app.Dispose()
    $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent ([IO.Path]::GetFullPath($Report)))
    [pscustomobject]@{dateUtc=[datetime]::UtcNow.ToString('o');machinePath=[bool]$MachinePath;isolatedFirstStart=[bool]$FirstStart;programming=[bool]$Programming;reducedRights=[bool]$StandardRights;cachedDownloads=[bool]$PackageCache;windowMs=$firstPaint;cliReadyMs=$ready;checks=$checks} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $Report
}
if(!$clean){throw 'COG did not exit normally.'}
