$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$files=@(git ls-files --cached)
if($LASTEXITCODE -ne 0 -or $files.Count -eq 0){throw 'Stage intended source files before auditing.'}
$errors=@()
foreach($file in $files){
    if($file -match '(^|/)(artifacts|bin|obj|browser-profile|\.codex)(/|$)|(^|/)auth\.json$|\.dpapi$|(^|/)\.env|\.pfx$'){$errors+='Prohibited path: '+$file;continue}
    if($file.EndsWith('.ico')){continue}
    $text=[IO.File]::ReadAllText((Join-Path (Get-Location) $file))
    $patterns=@('sk-(?:proj-|svcacct-)?[A-Za-z0-9_-]{24,}','gh[pousr]_[A-Za-z0-9]{24,}','github_pat_[A-Za-z0-9_]{24,}','-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----','eyJ[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]{10,}')
    foreach($pattern in $patterns){if($text -match $pattern){$errors+='Potential secret in '+$file;break}}
}
if($errors.Count){$errors|ForEach-Object{Write-Error $_ -ErrorAction Continue};throw 'Publication audit failed; secret values intentionally not printed.'}
Write-Output "PASS Publication audit: $($files.Count) staged files; no prohibited paths or matched credential patterns."
