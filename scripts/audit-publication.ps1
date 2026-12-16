# Windows PowerShell 7.4+ release gate. Read the actual staged and historical blobs.
# A modified working tree cannot conceal a sensitive value in the index.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$index=@(git -c core.quotepath=false ls-files --stage)
if($LASTEXITCODE -ne 0 -or $index.Count -eq 0){throw 'Stage intended source files before auditing.'}
$objects=@{}
$errors=[Collections.Generic.List[string]]::new()
$patterns=@('sk-(?:proj-|svcacct-)?[A-Za-z0-9_-]{24,}','gh[pousr]_[A-Za-z0-9]{24,}','github_pat_[A-Za-z0-9_]{24,}',
    '-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----','eyJ[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]{10,}',
    'xox[baprs]-[A-Za-z0-9-]{20,}','AKIA[A-Z0-9]{16}','(?:https?|ssh)://[^/\s:]+:[^/\s@]+@')
function Confirm-CogScreen([byte[]]$Data) {
    if($Data.Length -lt 45 -or [Convert]::ToHexString($Data,0,8) -ne '89504E470D0A1A0A'){return $false}
    $offset=8
    $hasPixels=$false
    while($offset+12 -le $Data.Length){
        $n=[Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($Data,$offset))
        $chunk=[Text.Encoding]::ASCII.GetString($Data,$offset+4,4)
        if($n -lt 0 -or $n -gt $Data.Length-12-$offset -or $chunk -cnotin 'IHDR','sRGB','gAMA','pHYs','IDAT','IEND'){return $false}
        if(($offset -eq 8) -ne ($chunk -ceq 'IHDR')){return $false}
        if($chunk -ceq 'IDAT'){$hasPixels=$true}
        $offset+=12+$n
        if($chunk -ceq 'IEND'){return ($n -eq 0 -and $hasPixels -and $offset -eq $Data.Length)}
    }
    return $false
}
function Read-CogObject([string]$Hash) {
    if($Hash -cnotmatch '^(?:[a-f0-9]{40}|[a-f0-9]{64})$'){throw 'Invalid Git object identifier.'}
    $request=[Text.Encoding]::ASCII.GetBytes($Hash+[char]10)
    $writer.Write($request,0,$request.Length)
    $writer.Flush()
    $header=''
    while(($b=$reader.ReadByte()) -ne 10){
        if($b -lt 32 -or $b -gt 126 -or $header.Length -gt 200){throw 'Invalid Git object header.'}
        $header+=[char]$b
    }
    if($header -notmatch "^$Hash blob ([0-9]+)$" -or [long]$Matches[1] -gt 2097152){throw 'Unreadable, non-blob or oversized Git object.'}
    $bytes=[byte[]]::new([int]$Matches[1])
    $reader.ReadExactly($bytes,0,$bytes.Length)
    if($reader.ReadByte() -ne 10){throw 'Incomplete Git object stream.'}
    return ,$bytes
}
function Inspect-CogEntry([string]$Hash,[string]$File,[switch]$Historical){
    if($File -match '(^|/)(?:artifacts|bin|obj|browser-profile|\.codex|environment-backups|\.git|\.vs)(?:/|$)|(^|/)(?:auth\.json|settings\.json|secrets\.json|universal-development-infrastructure\.json|android-sdk\.json|xampp\.json|\.env[^/]*)$|\.(?:pfx|p12|dpapi|pem|key|sqlite[0-9]?|log|dmp|db|exe|dll|zip|tgz|nupkg)(?:-wal|-shm)?$' -or
       $File.StartsWith('"') -or $File.Contains('\')){$errors.Add('Prohibited path in release tree.');return}
    $type=[IO.Path]::GetExtension($File).ToLowerInvariant()
    if($type -eq '.ico' -and $File -cne 'src/COG/cog.ico' -or
        $type -eq '.png' -and $File -cnotmatch '^docs/images/[a-z][a-z0-9-]*\.png$'){$errors.Add('Unreviewed image location.');return}
    if($objects.ContainsKey($Hash)){
        if($objects[$Hash] -ne $type -and ($type -in '.ico','.png' -or $objects[$Hash] -in '.ico','.png')){$errors.Add('Inconsistent binary entry types.')}
        return
    }
    $objects[$Hash]=$type
    $data=Read-CogObject $Hash
    if($type -eq '.png'){
        if(!(Confirm-CogScreen $data)){$errors.Add("Unexpected image metadata or structure in $File")}
        return
    }
    if($type -eq '.ico'){
        if($data.Length -lt 22 -or [BitConverter]::ToUInt32($data,0) -ne 65536){$errors.Add('Invalid application icon.')}
        return
    }
    if($data.Contains([byte]0)){$errors.Add("Unexpected binary in $File");return}
    try{$content=[Text.UTF8Encoding]::new($false,$true).GetString($data)}catch{$errors.Add("Non-UTF8 content in $File");return}
    foreach($pattern in $patterns){if($content -match $pattern){$errors.Add("Potential secret in $File");break}}
    if($content -match '(?i)[a-z]:[\\/]+(?:Users|xampp|develop)[\\/]+[^\s<>\\/]+|[\\/]memories_v2[\\/]|[\\/]environment-backups[\\/]\w+[\\/][0-9]{8}T'){
        # Four previously published reports used an old project working folder.
        # Keep history immutable. None can pass as staged release content.
        $previous=$Historical -and $File -ceq 'docs/ENGINEERING-REPORT.md' -and $Hash -in @(
            '6683911344b4c25a7741fe4bc829936f77fd52e5','d124566022f3f5bb61a3b9d87116d19966aa745f',
            '8b8d062b16773df82e49bbdf5deb4927ce072e40','dfe5fdf2f6cd7fa4304c12a2ef9f29006a819b4a')
        if(!$previous){$errors.Add("Potential workstation path in $File")}
    }
}
$info=[Diagnostics.ProcessStartInfo]::new((Get-Command git.exe -CommandType Application).Source)
$info.UseShellExecute=$false
$info.CreateNoWindow=$true
$info.RedirectStandardInput=$true
$info.RedirectStandardOutput=$true
$info.WorkingDirectory=(Get-Location).Path
$info.ArgumentList.Add('cat-file')
$info.ArgumentList.Add('--batch')
$proc=[Diagnostics.Process]::Start($info)
try{
    $writer=$proc.StandardInput.BaseStream
    $reader=$proc.StandardOutput.BaseStream
    foreach($entry in $index){
        if($entry -match '^100(?:644|755) ([a-f0-9]+) 0\t(.+)$'){Inspect-CogEntry $Matches[1] $Matches[2]}
        else{throw 'Unmerged, linked or unreadable index entry.'}
    }
    $commits=@(git rev-list --all)
    if($LASTEXITCODE -ne 0){throw 'Could not enumerate history.'}
    foreach($commit in $commits){
        $entries=@(git -c core.quotepath=false ls-tree -r $commit)
        if($LASTEXITCODE -ne 0){throw 'Could not inspect a committed tree.'}
        foreach($entry in $entries){
            if($entry -match '^100(?:644|755) blob ([a-f0-9]+)\t(.+)$'){Inspect-CogEntry $Matches[1] $Matches[2] -Historical}
            else{throw 'Unsupported source tree entry.'}
        }
    }
    $writer.Close()
    if(!$proc.WaitForExit(10000) -or $proc.ExitCode -ne 0){throw 'Git object verification did not finish normally.'}
}
finally{
    if($writer){$writer.Dispose()}
    if($reader){$reader.Dispose()}
    $proc.Dispose()
}
if($errors.Count){$errors|ForEach-Object{Write-Error $_ -ErrorAction Continue};throw 'Publication audit failed. Secret values intentionally withheld.'}
Write-Output "PASS Publication audit of $($index.Count) staged files, $($commits.Count) commits and $($objects.Count) distinct objects."
