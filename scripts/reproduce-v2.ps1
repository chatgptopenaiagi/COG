# Run only against an archived v2.0.0 build with no user profile attached.
param([Parameter(Mandatory)][string]$Exe)
$ErrorActionPreference='Stop'
if ((Get-Item -LiteralPath $Exe).VersionInfo.FileMajorPart -ne 2) { throw 'Expected a COG 2.x binary.' }
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class CogOriginalError { [DllImport("user32.dll")] public static extern IntPtr GetLastActivePopup(IntPtr hwnd); [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr w, IntPtr l); }'
$root=Join-Path ([IO.Path]::GetTempPath()) ('COG-v2-reproduction-'+[guid]::NewGuid().ToString('N'))
$homeDir=New-Item -ItemType Directory -Path (Join-Path $root 'empty-home') -Force
$info=[Diagnostics.ProcessStartInfo]::new((Resolve-Path -LiteralPath $Exe).Path)
$info.UseShellExecute=$false
$info.WorkingDirectory=$root
$info.ArgumentList.Add('--profile')
$info.ArgumentList.Add((Join-Path $root 'profile'))
$info.Environment['CODEX_HOME']=$homeDir.FullName
$info.Environment['PATH']=[Environment]::GetEnvironmentVariable('PATH','Machine')
$scope=[Windows.Automation.TreeScope]::Descendants
function Find-CogControl($parent,$property,$value){
    $parent.FindFirst($scope,[Windows.Automation.PropertyCondition]::new($property,$value))
}
function Wait-CogEvent([scriptblock]$condition){
    $deadline=[datetime]::UtcNow.AddSeconds(35)
    do{
        Start-Sleep -Milliseconds 150
        $result=& $condition
        if($result){ return $result }
    }while([datetime]::UtcNow -lt $deadline)
    throw 'Timed out before the original UI responded.'
}
$app=[Diagnostics.Process]::Start($info)
try {
    $handle=Wait-CogEvent { $app.Refresh(); if($app.MainWindowHandle -ne 0){$app.MainWindowHandle} }
    $window=[Windows.Automation.AutomationElement]::FromHandle($handle)
    $name=[Windows.Automation.AutomationElement]::NameProperty
    $id=[Windows.Automation.AutomationElement]::AutomationIdProperty
    $null=Wait-CogEvent { (Find-CogControl $window $id 'HomeStatus').Current.Name -match 'Codex CLI: Needs Attention' }
    (Find-CogControl $window $name 'SETTINGS').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    foreach($field in 'PowerShellPathBox','CodexPathBox'){
        $control=Wait-CogEvent { Find-CogControl $window $id $field }
        if($control.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value) { throw "Expected empty $field" }
        "Confirmed empty $field"
    }
    (Find-CogControl $window $name 'CODEX').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    (Wait-CogEvent { Find-CogControl $window $id 'TerminalButton' }).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $message='Wait for discovery or login to finish; required tools must be available.'
    $errorText=Wait-CogEvent { Find-CogControl $window $name $message }
    if ($errorText.Current.ProcessId -ne $app.Id) {throw 'Unexpected window owner.'}
    "Reproduced v2.0.0 after checks completed — $message"
    $dialog=[CogOriginalError]::GetLastActivePopup($handle)
    if ($dialog -eq $handle -or $dialog -eq 0) {throw 'Expected modal warning.'}
    $null=[CogOriginalError]::PostMessage($dialog,0x10,0,0)
    $null=Wait-CogEvent { $window.Current.IsEnabled }
} finally {
    if(!$app.HasExited){$null=$app.CloseMainWindow(); $null=$app.WaitForExit(4000)}
    $app.Dispose()
}
