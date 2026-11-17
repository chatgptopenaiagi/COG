$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$index=@(git ls-files --stage)
if($LASTEXITCODE -ne 0 -or $index.Count -eq 0){throw 'Stage intended source files before auditing.'}
$objects=@{}
$errors=@()
function InspectEntry([string]$Hash,[string]$File) {
    if($file -match '(^|/)(artifacts|bin|obj|browser-profile|\.codex)(/|$)|(^|/)auth\.json$|\.dpapi$|(^|/)\.env|\.pfx$'){$script:errors+='Prohibited path: '+$file;return}
    if($file.EndsWith('.ico') -or $objects.ContainsKey($Hash)){return}
    $objects[$Hash]=$true
    $size=git cat-file -s $Hash
    if($LASTEXITCODE -ne 0 -or [long]$size -gt 2097152){$script:errors+='Unreadable or oversized source blob: '+$file;return}
    # Inspect immutable Git objects, not a potentially different working-tree file.
    $text=(git cat-file blob $Hash) -join "`n"
    if($LASTEXITCODE -ne 0){throw 'Could not read a Git object for audit.'}
    $patterns=@('sk-(?:proj-|svcacct-)?[A-Za-z0-9_-]{24,}','gh[pousr]_[A-Za-z0-9]{24,}','github_pat_[A-Za-z0-9_]{24,}','-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----','eyJ[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]{10,}')
    foreach($pattern in $patterns){if($text -match $pattern){$script:errors+='Potential secret in '+$file;break}}
}
foreach($entry in $index){if($entry -match '^\d+ ([a-f0-9]+) 0\t(.+)$'){InspectEntry $Matches[1] $Matches[2]}else{throw 'Unmerged or unreadable index entry.'}}
$commits=@(git rev-list --all)
if($LASTEXITCODE -ne 0){throw 'Could not enumerate history.'}
foreach($commit in $commits){
    $entries=@(git ls-tree -r $commit)
    if($LASTEXITCODE -ne 0){throw 'Could not inspect a committed tree.'}
    foreach($entry in $entries){if($entry -match '^\d+ blob ([a-f0-9]+)\t(.+)$'){InspectEntry $Matches[1] $Matches[2]}else{throw 'Unsupported source tree entry.'}}
}
if($errors.Count){$errors|ForEach-Object{Write-Error $_ -ErrorAction Continue};throw 'Publication audit failed; secret values intentionally not printed.'}
Write-Output "PASS Publication audit: $($index.Count) staged files, $($commits.Count) commits, $($objects.Count) distinct text blobs; no prohibited paths or matched credential patterns."
