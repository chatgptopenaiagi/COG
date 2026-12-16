#requires -Version 7.4
# Render the compiled provider catalog without accessing any local inventory.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Core,
    [switch]$Verify
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$target=Join-Path $root 'docs/PROVIDERS.md'
$path=(Resolve-Path -LiteralPath $Core).Path
Add-Type -Path $path
if([Cog.DevelopmentCatalog].Assembly.Location -ne $path){throw 'Use a fresh PowerShell process to read the selected build.'}
$all=@([Cog.DevelopmentCatalog]::Capabilities())
$lab=@($all|Where-Object Functional -ne 'No workload')
$diagnostic=@($all|Where-Object Identification -eq 'Diagnostic command')
$groups=@($all|Group-Object Category | Sort-Object Name -Culture 'en-US')
if(!$all.Count -or ($all.Id|Sort-Object -Unique).Count -ne $all.Count){throw 'Missing provider definitions or duplicate IDs.'}
function Format-CogCell([string]$Value){
    return $Value.Replace('|','\|').Replace("`n",' ').Replace("`r",' ')
}
$lines=[Collections.Generic.List[string]]::new()
$lines.Add('# Instrument provider matrix')
$lines.Add('')
$lines.Add("COG 3.0 includes $($all.Count) tool definitions in $($groups.Count) categories. Of these, $($diagnostic.Count) offer diagnostic commands and $($lab.Count) have a controlled workload. The counts describe the compiled catalog. Each scan measures this computer separately.")
$lines.Add('')
$lines.Add('See the [verification report](VERIFICATION.md) for results on tested hardware and [Development Center guide](UNIVERSAL-DEVELOPMENT-CENTER.md) for scope and trust decisions. A documentation link identifies the upstream project or platform.')
$lines.Add('')
$lines.Add('- **Identification** describes the highest available identification method. A diagnostic command requires identity review or a trusted file.')
$lines.Add('- **Workload** names a disposable test in the lab. Target scope describes potential platforms. Only the results recorded for a run establish which targets passed.')
$lines.Add('- **Setup** names the product or manager that can supply this tool. Some entries are companion files. An existing compatible tool may satisfy the requirement. LLVM and Ollama require WinGet. Android SDK packages, Visual Studio workloads and Rustup repairs can require external approvals.')
$lines.Add('- **Repair** names the route for reviewing a fix. Reselect or rescan only changes the COG selection. A catalog entry does not guarantee a supported repair on every system.')
$lines.Add('')
$lines.Add('Regenerate with [export-providers.ps1](../scripts/export-providers.ps1) from a trusted build. No workstation inventory is used.')
foreach($group in $groups){
    $lines.Add('')
    $lines.Add("## $($group.Name)")
    $lines.Add('')
    $lines.Add('| Tool | ID | Identification | Workload | Target scope | Setup | Repair |')
    $lines.Add('|---|---|---|---|---|---|---|')
    foreach($d in $group.Group|Sort-Object Id -Culture 'en-US'){
        if($d.Documentation -notmatch '^https://[^\s]+$'){throw 'Review provider URL.'}
        $label=Format-CogCell $d.Name
        $link=$d.Documentation.Replace('(','%28').Replace(')','%29')
        $cells=@("[$label]($link)",('`'+$d.Id+'`'),$d.Identification,$d.Functional,($d.Targets -join ', '),$d.Installation,$d.Repair)
        $lines.Add('| '+(($cells|ForEach-Object { Format-CogCell $_ }) -join ' | ')+' |')
    }
}
$content=($lines -join "`n")+"`n"
if($Verify){
    if([IO.File]::ReadAllText($target).Replace("`r`n","`n") -cne $content){throw 'Provider documentation differs from the compiled application.'}
}else{[IO.File]::WriteAllText($target,$content,[Text.UTF8Encoding]::new($false))}
"Provider catalog matches $($all.Count) definitions and $($lab.Count) workloads."
