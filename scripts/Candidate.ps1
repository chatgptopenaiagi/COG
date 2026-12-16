# Shared by the build, private test runners and release gate. Never copy a
# working directory, its tests or its machine inventory into a distribution.
function Get-CogFileDigest([string]$Path) {
    $stream=[IO.File]::OpenRead($Path)
    try {return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant()}
    finally {$stream.Dispose()}
}
function Get-CogFileList([string]$Base,[IO.FileInfo[]]$Files) {
    foreach($file in $Files|Sort-Object FullName -Culture 'en-US'){
        if($file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){throw 'Build manifests require ordinary local files.'}
        $rel=[IO.Path]::GetRelativePath($Base,$file.FullName).Replace('\','/')
        if($rel.StartsWith('../') -or [IO.Path]::IsPathRooted($rel)){throw 'Unexpected file outside the manifest root.'}
        [pscustomobject]@{name=$rel;sha256=Get-CogFileDigest $file.FullName}
    }
}
function Get-CogInputs([string]$SourceRoot) {
    $dirs='src','tests','installer','scripts'|ForEach-Object {Join-Path $SourceRoot $_}
    $files=@(Get-ChildItem -LiteralPath $dirs -Recurse -File -Force|Where-Object {[IO.Path]::GetRelativePath($SourceRoot,$_.FullName) -notmatch '\\(bin|obj)\\'})+
        @(Get-Item -LiteralPath (Join-Path $SourceRoot 'Directory.Build.props'),(Join-Path $SourceRoot 'global.json'))
    Get-CogFileList $SourceRoot $files
}
function Confirm-CogFileList([object[]]$Saved,[object[]]$Current,[string]$Kind) {
    $map=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach($row in $Saved){
        if($row.sha256 -cnotmatch '^[a-f0-9]{64}$' -or !$map.TryAdd($row.name,$row.sha256)){throw "Invalid $Kind manifest."}
    }
    foreach($row in $Current){
        if($row.sha256 -cne $map[$row.name]){throw "Changed or new $Kind file. Rebuild before repeating verification. $($row.name)"}
        $null=$map.Remove($row.name)
    }
    if($map.Count -ne 0 -or $Current.Count -eq 0){throw "Missing $Kind files. Repeat the build."}
}
function Read-CogCandidate([string]$SourceRoot,[string]$RunName) {
    if($RunName -cnotmatch '^[a-zA-Z0-9][a-zA-Z0-9-]{0,40}$'){throw 'Invalid build name.'}
    $folder=(Resolve-Path -LiteralPath (Join-Path $SourceRoot "artifacts\$RunName")).Path
    if($folder -ne [IO.Path]::Combine($SourceRoot,'artifacts',$RunName) -or
       (Get-Item -LiteralPath $folder).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
       (Get-Item -LiteralPath (Split-Path -Parent $folder)).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){
        throw 'Build discovery requires an ordinary local staging folder.'
    }
    $evidence=Join-Path $folder 'evidence'
    $release=Join-Path $folder 'release'
    $manifest=Join-Path $evidence 'payload.json'
    $source=Join-Path $evidence 'inputs.json'
    $tests=Join-Path $evidence 'harness.json'
    $harness=Join-Path $folder 'harness'
    $build=Join-Path $evidence 'build.json'
    $data=Get-Content -LiteralPath $build -Raw|ConvertFrom-Json
    if($data.version -ne '3.0.0' -or $data.rid -ne 'win-x64' -or
       (Get-CogFileDigest $manifest) -cne $data.manifestSha256 -or
       (Get-CogFileDigest $source) -cne $data.inputsSha256 -or
       (Get-CogFileDigest $tests) -cne $data.harnessSha256 -or
       (Get-CogFileDigest (Join-Path $evidence 'runtime-notices.txt')) -cne $data.noticesSha256){
        throw 'Candidate metadata does not match the recorded build.'
    }
    $suite=@(Get-CogFileList $harness (Get-ChildItem -LiteralPath $harness -Recurse -File -Force))
    Confirm-CogFileList (Get-Content -LiteralPath $tests -Raw|ConvertFrom-Json) $suite 'test harness'
    Confirm-CogFileList (Get-Content -LiteralPath $source -Raw|ConvertFrom-Json) (Get-CogInputs $SourceRoot) 'build input'
    $files=[ordered]@{
        'COG-Setup-3.0.0-win-x64.exe'=$data.setupSha256
        'COG-Portable-3.0.0-win-x64.zip'=$data.portableSha256
        'COG-3.0.0-win-x64.exe'=$data.singleSha256
    }
    foreach($pair in $files.GetEnumerator()){
        if((Get-CogFileDigest (Join-Path $release $pair.Key)) -cne $pair.Value){throw 'A distribution artifact changed.'}
    }
    $payload=@(Get-Content -LiteralPath $manifest -Raw|ConvertFrom-Json)
    if($payload.Count -ne $data.payloadCount){throw 'Unexpected file count in release payload.'}
    $tree=Join-Path $folder 'publish-3.0.0'
    $entries=Get-CogFileList $tree (Get-ChildItem -LiteralPath $tree -Recurse -File -Force)
    Confirm-CogFileList $payload $entries 'published runtime'
    [pscustomobject]@{Folder=$folder;Evidence=$evidence;Release=$release;Payload=$tree;Data=$data;Files=$files;Id=(Get-CogFileDigest $build)}
}

function Confirm-CogSourceArchive([string]$Path,[string]$Commit) {
    if($Commit -cnotmatch '^(?:[a-f0-9]{40}|[a-f0-9]{64})$'){throw 'Use a full commit ID.'}
    $saved=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    $listing=@(git -c core.quotepath=false ls-tree -r $Commit)
    if($LASTEXITCODE -ne 0 -or $listing.Count -eq 0){throw 'Unreadable source tree.'}
    foreach($line in $listing){
        if($line -cnotmatch '^100(?:644|755) blob ([a-f0-9]+)\t(.+)$'){throw 'Unsupported source archive entry.'}
        $saved.Add('COG-3.0.0/'+$Matches[2],$Matches[1])
    }
    $algorithm=if($Commit.Length -eq 40){[Security.Cryptography.HashAlgorithmName]::SHA1}else{[Security.Cryptography.HashAlgorithmName]::SHA256}
    $zip=[IO.Compression.ZipFile]::OpenRead($Path)
    try {
        foreach($file in $zip.Entries){
            $key=$file.FullName
            if($key -notmatch '^COG-3\.0\.0/' -or $key.Contains('\') -or $key.Contains('../') -or $key.Contains(':')){
                throw 'Unexpected source archive path.'
            }
            if($file.Name -eq '' -and $file.Length -eq 0){continue}
            if(!$saved.ContainsKey($key) -or $file.Length -gt 2097152){throw 'Unknown, duplicate or oversized source file.'}
            $digest=[Security.Cryptography.IncrementalHash]::CreateHash($algorithm)
            $inputStream=$file.Open()
            try{
                $digest.AppendData([Text.Encoding]::ASCII.GetBytes('blob '+$file.Length+[char]0))
                $buffer=[byte[]]::new(65536)
                while(($n=$inputStream.Read($buffer,0,$buffer.Length)) -gt 0){$digest.AppendData($buffer,0,$n)}
                $actual=[Convert]::ToHexString($digest.GetHashAndReset()).ToLowerInvariant()
            }finally{$inputStream.Dispose();$digest.Dispose()}
            if($actual -cne $saved[$key]){throw "Archived bytes differ from Git at $key"}
            $null=$saved.Remove($key)
        }
    }finally{$zip.Dispose()}
    if($saved.Count){throw 'The source distribution omitted tracked files.'}
    return $listing.Count
}
