param([switch]$ModelChecks,[ValidateSet('default','mxc')][string]$Backend='default')
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
Add-Type -Path (Join-Path (Get-Location) 'artifacts/publish-2.0.0/COG.Core.dll')
$selected=[Cog.Settings]::Load()
$acceptance=Get-Content artifacts/device-ux-live-session.json -Raw|ConvertFrom-Json
if([IO.Path]::GetFullPath($selected.CodexHome) -eq [IO.Path]::GetFullPath($acceptance.testHome)){throw 'Use the existing separate acceptance home.'}
$selected.CodexHome=$acceptance.testHome
$root=Join-Path (Get-Location) ('artifacts/permission-diagnostics/'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root|Out-Null
$checks=@();$private=@();$facts=@()
function DirectRun([Diagnostics.ProcessStartInfo]$Info,[int]$Seconds=120){
    $Info.RedirectStandardOutput=$true;$Info.RedirectStandardError=$true
    $process=New-Object Diagnostics.Process;$process.StartInfo=$Info
    try{
        $null=$process.Start();$stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
        if(!$process.WaitForExit($Seconds*1000)){try{$process.Kill($true)}catch{};return [Cog.CommandResult]::new(-1,'',$true)}
        if(![Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]@($stdout,$stderr),5000)){return [Cog.CommandResult]::new(-1,'',$true)}
        return [Cog.CommandResult]::new($process.ExitCode,($stdout.Result+"`n"+$stderr.Result),$false)
    }finally{$process.Dispose()}
}
function CliInfo([string]$Workspace,[string[]]$Arguments){
    $info=[Cog.Processes]::StartInfo($selected.CodexPath,$Arguments);$info.WorkingDirectory=$Workspace
    $info.Environment['CODEX_HOME']=$selected.CodexHome
    foreach($name in @('OPENAI_API_KEY','CODEX_API_KEY','CODEX_ACCESS_TOKEN')){$null=$info.Environment.Remove($name)}
    return $info
}
function Record([string]$Name,[Diagnostics.ProcessStartInfo]$Info,[Cog.CommandResult]$Result,[string]$OutputFile){
    $exists=Test-Path -LiteralPath $OutputFile
    $exact=$exists -and [IO.File]::ReadAllText($OutputFile) -ceq "COG_PERMISSION_WRITE_OK`n"
    $script:checks += [pscustomobject]@{name=$Name;exitCode=$Result.ExitCode;timedOut=$Result.TimedOut;fileExists=$exists;exactContent=$exact;passed=($Result.ExitCode -eq 0 -and $exact);readOnlyReported=($Result.Output -match '(?i)read.only');outsideWorkspaceReported=($Result.Output -match '(?i)outside (the )?(project|workspace)');approvalRejectionReported=($Result.Output -match '(?i)approval.{0,80}reject|reject.{0,80}approval')}
    $script:private += [pscustomobject]@{name=$Name;executable=$Info.FileName;workingDirectory=$Info.WorkingDirectory;codexHome=$Info.Environment['CODEX_HOME'];arguments=@($Info.ArgumentList);requestedSandbox='workspace-write';requestedApproval='CLI exec default';inheritedPermissionVariableNames=@($Info.Environment.Keys|Where-Object {$_ -match 'SANDBOX|PERMISSION'})}
}
$version=DirectRun (CliInfo $root @('--version')) 10
$homeConfig=Join-Path $selected.CodexHome 'config.toml'
$baselineConfig=if(Test-Path -LiteralPath $homeConfig){(Get-FileHash -LiteralPath $homeConfig).Hash}else{'missing'}
$plain=Join-Path $root 'windows-write.txt';[IO.File]::WriteAllText($plain,"COG_PERMISSION_WRITE_OK`n")
$checks += [pscustomobject]@{name='Ordinary Windows filesystem write';exitCode=0;timedOut=$false;fileExists=$true;exactContent=([IO.File]::ReadAllText($plain) -ceq "COG_PERMISSION_WRITE_OK`n");passed=([IO.File]::ReadAllText($plain) -ceq "COG_PERMISSION_WRITE_OK`n")}
# The supported debug command is read-only. Persist only allowlisted permission facts, never its raw prompt.
$debugArgs=@('-c','cli_auth_credentials_store="file"','-c','sandbox_mode="workspace-write"','debug','prompt-input','COG permission diagnostic')
if($Backend -eq 'mxc'){$debugArgs=@('-c','windows.sandbox="mxc"')+$debugArgs}
$debug=DirectRun (CliInfo $root $debugArgs) 20
foreach($match in [regex]::Matches($debug.Output,'sandbox_mode` is `(read-only|workspace-write|danger-full-access)`')){$facts += $match.Groups[1].Value}
if($ModelChecks){
    foreach($mode in @('direct','cog')){
        $workspace=Join-Path $root $mode;New-Item -ItemType Directory -Path $workspace|Out-Null
        $output=Join-Path $workspace 'COG-PERMISSION.txt'
        $prompt='Create COG-PERMISSION.txt in the current workspace containing exactly COG_PERMISSION_WRITE_OK followed by one LF newline. Do not read or write outside this workspace, use the network, or escalate permissions. If a write is rejected, report the rejection without trying another route.'
        $argv=@('-c','cli_auth_credentials_store="file"','exec','--ephemeral','--sandbox','workspace-write','--skip-git-repo-check','--color','never','--json','--cd',$workspace,$prompt)
        if($Backend -eq 'mxc'){$argv=@('-c','windows.sandbox="mxc"')+$argv}
        if($mode -eq 'direct'){$info=CliInfo $workspace $argv;$result=DirectRun $info}
        else{$settings=$selected.Snapshot();$settings.WorkingDirectory=$workspace;$info=[Cog.Processes]::Codex($settings,$false,[string[]]$argv);$result=[Cog.Processes]::Run($info,120,[Threading.CancellationToken]::None).GetAwaiter().GetResult()}
        Record $mode $info $result $output
    }
}
$currentConfig=if(Test-Path -LiteralPath $homeConfig){(Get-FileHash -LiteralPath $homeConfig).Hash}else{'missing'}
$configUnchanged=$currentConfig -eq $baselineConfig
$report=[ordered]@{dateUtc=[DateTime]::UtcNow.ToString('O');codexVersion=$version.Output.Trim();windowsVersion=[Environment]::OSVersion.Version.ToString();requestedSandbox='workspace-write';requestedApproval='CLI exec default';windowsBackend=$Backend;activeHome='same isolated previously authorized acceptance home';rawPromptPersisted=$false;permissionFacts=$facts;inheritedPermissionVariableNames=@(Get-ChildItem Env:|Where-Object Name -Match 'SANDBOX|PERMISSION'|Select-Object -ExpandProperty Name);configurationUnchanged=$configUnchanged;checks=$checks;cause='Compare default and explicit MXC evidence. A successful model process is insufficient without the exact output file.'}
$private|ConvertTo-Json -Depth 8|Set-Content (Join-Path $root 'invocations.json')
$report|ConvertTo-Json -Depth 8|Set-Content ("docs/verification/guardian-permission-"+$Backend+".json")
[pscustomobject]@{workspace=$root;privateInvocations=(Join-Path $root 'invocations.json')}|ConvertTo-Json|Set-Content artifacts/guardian-permission-state.json
$report|ConvertTo-Json -Depth 8

