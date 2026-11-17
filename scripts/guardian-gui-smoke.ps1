param([string]$Exe,[string]$Profile,[string]$Report="$PSScriptRoot\..\artifacts\guardian-executable-tests.json")
$ErrorActionPreference='Stop'
$selectedProfile=Get-Content -LiteralPath (Join-Path $Profile 'settings.json') -Raw|ConvertFrom-Json
$ownerProfile=Get-Content -LiteralPath (Join-Path $env:LOCALAPPDATA 'COG/settings.json') -Raw|ConvertFrom-Json
if([IO.Path]::GetFullPath($selectedProfile.CodexHome) -eq [IO.Path]::GetFullPath($ownerProfile.CodexHome)){throw 'GUI acceptance must use the separate authorized Codex home; official interactive Codex may persist its own terminal preferences.'}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class CogWindowCapture { [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags); [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr window, int id); [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr window, uint msg, IntPtr w, IntPtr l); }'
$checks=@();$app=$null;$child=$null;$codex=$null
function Check([string]$Name,[bool]$Passed){$script:checks += [pscustomobject]@{name=$Name;passed=$Passed};Write-Output "$Passed $Name";if(!$Passed){throw $Name}}
try{
    $app=Start-Process -FilePath $Exe -ArgumentList @('--profile',('"'+$Profile+'"')) -WorkingDirectory $Profile -WindowStyle Normal -PassThru
    $deadline=[DateTime]::UtcNow.AddSeconds(30)
    do{Start-Sleep -Milliseconds 200;$app.Refresh()}until($app.MainWindowHandle -ne 0 -or $app.HasExited -or [DateTime]::UtcNow -gt $deadline)
    Check 'Installed COG.exe creates native window from isolated profile' ($app.MainWindowHandle -ne 0 -and !$app.HasExited)
    $window=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle);$scope=[Windows.Automation.TreeScope]::Descendants
    function FindName([string]$Name){$window.FindFirst($scope,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,$Name)))}
    $deadline=[DateTime]::UtcNow.AddSeconds(80)
    do{Start-Sleep -Milliseconds 300;$status=$window.FindAll($scope,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Text)))|Where-Object {$_.Current.Name -like 'PowerShell:*ChatGPT: Connected*'}}until($status -or [DateTime]::UtcNow -gt $deadline)
    Check 'Installed Home verifies existing ChatGPT connection' ($null -ne $status)
    foreach($name in @('HOME','CODEX','AUTHENTICATION','GUARDIAN','RECOVERY','CREDENTIAL VAULT','GITHUB','SETTINGS','DIAGNOSTICS')){Check "Native navigation available: $name" ($null -ne (FindName $name))}
    $rect=$window.Current.BoundingRectangle;$bitmap=New-Object Drawing.Bitmap ([int]$rect.Width),([int]$rect.Height);$graphics=[Drawing.Graphics]::FromImage($bitmap);$dc=$graphics.GetHdc();$captured=[CogWindowCapture]::PrintWindow($app.MainWindowHandle,$dc,2);$graphics.ReleaseHdc($dc);$bitmap.Save((Join-Path $PSScriptRoot '..\artifacts\guardian-home.png'));$graphics.Dispose();$bitmap.Dispose()
    Start-Sleep -Seconds 2
    (FindName 'CODEX').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select();Start-Sleep -Milliseconds 150
    (FindName 'OPEN CODEX CLI').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $deadline=[DateTime]::UtcNow.AddSeconds(30);$dialog=$null
    do{Start-Sleep -Milliseconds 100;$dialog=[Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Descendants,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty,$app.Id)))|Where-Object {$_.Current.ProcessId -eq $app.Id -and $_.Current.Name -eq 'COG — confirm action'}|Select-Object -First 1}until($dialog -or [DateTime]::UtcNow -gt $deadline)
    Check 'Beginner launch explains action before execution' ($null -ne $dialog)
    $yes=$dialog.FindFirst($scope,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::AutomationIdProperty,'6')))
    $null=[CogWindowCapture]::SendMessage([CogWindowCapture]::GetDlgItem([IntPtr]$dialog.Current.NativeWindowHandle,6),0xF5,[IntPtr]::Zero,[IntPtr]::Zero)
    $deadline=[DateTime]::UtcNow.AddSeconds(20)
    do{Start-Sleep -Milliseconds 250;$child=Get-CimInstance Win32_Process -Filter "ParentProcessId=$($app.Id) AND Name='pwsh.exe'"|Where-Object {$_.CommandLine -match 'workspace-write'}|Select-Object -First 1;if($child){$codex=Get-CimInstance Win32_Process -Filter "ParentProcessId=$($child.ProcessId) AND Name='codex.exe'"|Select-Object -First 1}}until($codex -or [DateTime]::UtcNow -gt $deadline)
    Check 'Installed GUI opens actual Codex in visible PowerShell' ($null -ne $codex)
    Check 'Actual terminal uses normal sandbox and approvals' ($codex.CommandLine -match 'workspace-write' -and $codex.CommandLine -match 'on-request')
    Check 'Application responsive during interactive CLI session' (!$app.HasExited -and $app.Responding)
}
finally{
    if($codex -and (Get-Process -Id $codex.ProcessId -ErrorAction SilentlyContinue)){Stop-Process -Id $codex.ProcessId -Force}
    if($child -and (Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue)){Stop-Process -Id $child.ProcessId -Force}
    if($app -and !$app.HasExited){$null=$app.CloseMainWindow();if(!$app.WaitForExit(5000)){$app.Kill()}}
    [pscustomobject]@{dateUtc=[DateTime]::UtcNow.ToString('O');version='2.0.0';checks=$checks}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $Report
}



