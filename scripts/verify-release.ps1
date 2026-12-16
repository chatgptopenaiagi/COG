#requires -Version 7.4
# Read-only verification of the signed-off local files, a draft or public downloads.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RunName,
    [ValidateSet('Local','Draft','Public')][string]$Phase='Local'
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Candidate.ps1')
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$repo='chatgptopenaiagi/COG'
$tag='v3.0.0'
function Get-CogPublicFile([string]$Url,[string]$Destination) {
    $request=[Uri]$Url
    if($request.Scheme -cne 'https' -or $request.Host -cne 'github.com' -or $request.UserInfo -or
       $request.AbsolutePath -cne "/$repo/releases/download/$tag/$([IO.Path]::GetFileName($Destination))"){
        throw 'Unexpected public asset URL.'
    }
    # No GitHub token. Validate all response bytes regardless of the redirect target.
    $client=[Net.Http.HttpClient]::new()
    $client.Timeout=[TimeSpan]::FromMinutes(10)
    $client.DefaultRequestHeaders.UserAgent.ParseAdd('COG-release-verification/3.0')
    try{
        $data=$client.GetByteArrayAsync($request).GetAwaiter().GetResult()
        $file=[IO.File]::Open($Destination,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
        try{$file.Write($data)}finally{$file.Dispose()}
    }catch{throw "Public download failed for $([IO.Path]::GetFileName($Destination))."}
    finally{$client.Dispose()}
}
Push-Location $root
try {
    $candidate=Read-CogCandidate $root $RunName
    $folder=Join-Path $candidate.Folder 'verified'
    $expected='COG-Setup-3.0.0-win-x64.exe','COG-Portable-3.0.0-win-x64.zip','COG-3.0.0-win-x64.exe',
        'COG-Source-3.0.0.zip','INSTALLATION.md','RECOVERY.md','SECURITY.md','ENGINEERING-REPORT.md','VERIFICATION.md',
        'TROUBLESHOOTING.md','UNIVERSAL-DEVELOPMENT-CENTER.md','PROVIDERS.md','COMPATIBILITY.md','THIRD-PARTY-NOTICES.md',
        'RELEASE-NOTES.md','PUBLICATION-VERIFICATION.json','SHA256SUMS.txt'
    $local=@(Get-ChildItem -LiteralPath $folder -Force)
    if($local.Count -ne $expected.Count -or @($local|Where-Object {$_.PSIsContainer -or $_.Name -cnotin $expected -or
        $_.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)}).Count){throw 'Unexpected local asset list.'}
    $list=Join-Path $folder 'SHA256SUMS.txt'
    $digests=@{'SHA256SUMS.txt'=Get-CogFileDigest $list}
    foreach($line in Get-Content -LiteralPath $list){
        if($line -cnotmatch '^([a-f0-9]{64})  ([a-zA-Z0-9._-]+)$' -or $Matches[2] -cnotin $expected -or
           $digests.ContainsKey($Matches[2])){throw 'Invalid or duplicate checksum line.'}
        $digests[$Matches[2]]=$Matches[1]
    }
    if($digests.Count -ne $expected.Count){throw 'Incomplete checksum list.'}
    foreach($name in $expected){
        if($digests[$name] -cne (Get-CogFileDigest (Join-Path $folder $name))){throw "Changed asset $name"}
    }
    foreach($pair in $candidate.Files.GetEnumerator()){
        if($digests[$pair.Key] -cne $pair.Value){throw 'A distribution hash no longer matches the original build.'}
    }
    $verified=Get-Content -LiteralPath (Join-Path $folder 'PUBLICATION-VERIFICATION.json') -Raw|ConvertFrom-Json
    $commit=git rev-parse --verify HEAD
    if($LASTEXITCODE -ne 0 -or $verified.commit -cne $commit -or $verified.build -cne $candidate.Id -or
        (Confirm-CogSourceArchive (Join-Path $folder 'COG-Source-3.0.0.zip') $commit) -ne $verified.sourceFiles){
        throw 'Commit or source archive mismatch.'
    }
    $output=(New-Item -ItemType Directory -Path (Join-Path $candidate.Evidence ("check-$Phase-"+[guid]::NewGuid().ToString('N')))).FullName
    if($Phase -ne 'Local'){
        if((git rev-parse --verify "$tag^{commit}") -cne $commit){throw 'Tag is not at the approved commit.'}
        $remote=@(git ls-remote --tags origin "refs/tags/$tag^{}")
        if($LASTEXITCODE -ne 0 -or $remote.Count -ne 1 -or $remote[0].Split([char]9)[0] -cne $commit){throw 'Remote annotated tag mismatch.'}
        if($Phase -eq 'Draft'){
            $state=gh release view $tag --repo $repo --json tagName,isDraft,assets|ConvertFrom-Json
            if($LASTEXITCODE -ne 0 -or !$state.isDraft -or $state.tagName -cne $tag){throw 'The expected draft was not found.'}
        }else{
            $state=Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/tags/$tag" -Headers @{Accept='application/vnd.github+json'}
            if($state.draft -or $state.prerelease -or $state.tag_name -cne $tag){throw 'Expected a public stable release.'}
        }
        if($state.assets.Count -ne $expected.Count -or @($state.assets.name|Sort-Object -Unique).Count -ne $expected.Count){
            throw 'Unexpected number of remote assets.'
        }
        foreach($asset in $state.assets){
            if($asset.name -cnotin $expected -or $asset.state -ne 'uploaded' -or
               $asset.digest -cne ('sha256:'+$digests[$asset.name]) -or
               $asset.size -ne (Get-Item -LiteralPath (Join-Path $folder $asset.name)).Length){
                throw 'GitHub asset metadata differs from the release manifest.'
            }
        }
        if($Phase -eq 'Draft'){
            gh release download $tag --repo $repo --dir $output
            if($LASTEXITCODE -ne 0){throw 'Draft download failed.'}
        }
        foreach($asset in $state.assets){
            $target=Join-Path $output $asset.name
            if($Phase -eq 'Public'){
                Get-CogPublicFile $asset.browser_download_url $target
            }
            if((Get-CogFileDigest $target) -cne $digests[$asset.name]){throw "Downloaded file differs from local evidence. $($asset.name)"}
            Write-Output "PASS $Phase $($asset.name)"
        }
    }
    $summary=[ordered]@{
        repository=$repo;tag=$tag;commit=$commit;stage=$Phase;utc=[datetime]::UtcNow.ToString('o')
        numberOfFiles=$digests.Count;sha256=$digests;anonymousPublicDownloads=($Phase -eq 'Public')
    }
    $summary|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $output 'receipt.json') -Encoding utf8NoBOM
    Write-Output "$Phase verification passed for all $($digests.Count) files. Receipt $([IO.Path]::GetFileName($output))"
}finally{Pop-Location}
