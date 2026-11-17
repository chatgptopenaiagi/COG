param([string]$Exe = "$PSScriptRoot\..\artifacts\publish\COG.exe", [string]$Report = "$PSScriptRoot\..\artifacts\gui-tests.json", [switch]$Terminal)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
$checks = @()
function Check([string]$Name,[bool]$Passed) { $script:checks += [pscustomobject]@{name=$Name;passed=$Passed}; Write-Output "$Passed $Name"; if(!$Passed){throw $Name} }
$app = Start-Process -FilePath $Exe -PassThru
try {
    $deadline=(Get-Date).AddSeconds(45)
    do { Start-Sleep -Milliseconds 500; $app.Refresh() } until ($app.MainWindowHandle -ne 0 -or $app.HasExited -or (Get-Date) -gt $deadline)
    Check 'GUI creates a visible top-level window' ($app.MainWindowHandle -ne 0 -and !$app.HasExited)
    $window=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
    $scope=[Windows.Automation.TreeScope]::Descendants
    function FindName([string]$Name) { $window.FindFirst($scope,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,$Name))) }
    $deadline=(Get-Date).AddSeconds(60)
    do { Start-Sleep -Milliseconds 500; $auth=FindName 'Authenticated with ChatGPT' } until($auth -or (Get-Date) -gt $deadline)
    Check 'Home reports verified existing ChatGPT login' ($null -ne $auth)
    foreach($tab in @('Credential vault','Browser & settings','Diagnostics','Activity','Home')) {
        $element=FindName $tab
        Check "Navigation tab exists: $tab" ($null -ne $element)
        $element.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 200
    }
    $rect=$window.Current.BoundingRectangle
    $bitmap=New-Object Drawing.Bitmap ([int]$rect.Width),([int]$rect.Height)
    $graphics=[Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen([int]$rect.X,[int]$rect.Y,0,0,$bitmap.Size)
    $bitmap.Save((Join-Path (Split-Path $Report) 'cog-home.png'))
    $graphics.Dispose(); $bitmap.Dispose()
    if($Terminal) {
        $button=FindName 'OPEN CODEX CLI'; $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        $deadline=(Get-Date).AddSeconds(20); $child=$null; $codex=$null
        do {
            Start-Sleep -Milliseconds 500
            $child=Get-CimInstance Win32_Process -Filter "ParentProcessId=$($app.Id) AND Name='pwsh.exe'" | Where-Object {$_.CommandLine -match 'workspace-write'} | Select-Object -First 1
            if($child){$codex=Get-CimInstance Win32_Process -Filter "ParentProcessId=$($child.ProcessId) AND Name='codex.exe'" | Select-Object -First 1}
        } until($codex -or (Get-Date) -gt $deadline)
        Check 'GUI starts real Codex through PowerShell 7.7' ($null -ne $codex -and $child.ExecutablePath -like '*\7.7\pwsh.exe')
        Check 'Terminal uses normal sandbox and approvals' ($codex.CommandLine -match 'workspace-write' -and $codex.CommandLine -match 'on-request')
        Stop-Process -Id $codex.ProcessId -Force
        if(Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue){Stop-Process -Id $child.ProcessId -Force}
    }
    Check 'GUI remains responsive' (!$app.HasExited -and $app.Responding)
}
finally {
    if(!$app.HasExited){$null=$app.CloseMainWindow(); if(!$app.WaitForExit(5000)){$app.Kill()}}
    [pscustomobject]@{dateUtc=[DateTime]::UtcNow.ToString('o');checks=$checks} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $Report
}
