param([ValidateSet('Status','Refresh','StartLogin','Confirm','CancelLogin','Terminal','Close')][string]$Action='Status')
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$app=Get-Process COG -ErrorAction Stop | Select-Object -First 1
$window=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
$scope=[Windows.Automation.TreeScope]::Descendants
function FindName([string]$Name){$window.FindFirst($scope,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,$Name)))}
function InvokeName([string]$Name){$element=FindName $Name;if(!$element){throw "Missing control: $Name"};$element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
if($Action -eq 'Close'){$null=$app.CloseMainWindow();if(!$app.WaitForExit(5000)){throw 'COG did not close gracefully'};exit}
if($Action -eq 'Confirm'){
    # Caller must already have authorized this isolated-home login; never handles browser consent.
    $byProcess=New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty,$app.Id)
    $byName=New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,'Yes')
    $yes=[Windows.Automation.AutomationElement]::RootElement.FindFirst($scope,(New-Object Windows.Automation.AndCondition($byProcess,$byName)))
    if(!$yes){throw 'Expected COG confirmation not found'}
    $yes.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke();exit
}
$homeTab=FindName 'Home';$homeTab.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
switch($Action){
    'Refresh'{InvokeName 'Refresh status'}
    'StartLogin'{InvokeName 'LOGIN WITH CHATGPT'}
    'CancelLogin'{InvokeName 'Cancel login'}
    'Terminal'{InvokeName 'OPEN CODEX CLI'}
    'Status'{
        $auth=$window.FindFirst($scope,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::AutomationIdProperty,'AuthText')))
        $button=FindName 'LOGIN WITH CHATGPT'
        [pscustomobject]@{ProcessId=$app.Id;Responding=$app.Responding;Authentication=$auth.Current.Name;LoginButtonEnabled=$button.Current.IsEnabled}|ConvertTo-Json -Compress
    }
}
