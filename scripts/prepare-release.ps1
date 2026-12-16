#requires -Version 7.4
# Local gate and assembly only. Never pushes a ref or edits GitHub.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RunName,
    [switch]$SummaryOnly
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Candidate.ps1')
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
function Test-CogCheckList($List,[string]$Name){
    if(!$List -or $List.Count -eq 0 -or @($List|Where-Object {$_.passed -isnot [bool] -or !$_.passed}).Count){
        throw "Failed or missing $Name checks."
    }
    return $List.Count
}
function Read-CogReport([string]$Directory,[string]$File){
    return Get-Content -LiteralPath (Join-Path $Directory $File) -Raw | ConvertFrom-Json
}
function Find-CogPassedReport([string]$Pattern,[string]$File){
    $items=Get-ChildItem -LiteralPath $candidate.Evidence -Directory -Filter $Pattern|Sort-Object LastWriteTimeUtc -Descending
    foreach($d in $items){
        if($d.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){throw 'Unexpected link in the verification directory.'}
        if(!(Test-Path -LiteralPath (Join-Path $d.FullName $File))){continue}
        $r=Read-CogReport $d.FullName $File
        if($r.candidate -cne $candidate.Id){continue}
        if($r.passed -isnot [bool] -or !$r.passed){throw "Latest matching $Pattern run did not pass. Investigate and repeat."}
        return [pscustomobject]@{Directory=$d.FullName;Result=$r}
    }
    throw "Required verification is absent for this build. Missing $Pattern."
}
Push-Location $root
try {
    $candidate=Read-CogCandidate $root $RunName
    $dist=Find-CogPassedReport 'test-All-*' 'distribution.json'
    $result=$dist.Result
    if($result.suite -cne 'All' -or !$result.upgrade -or !$result.sandboxWrite -or !$result.updates -or !$result.notices -or
       $result.setup -cne $candidate.Data.setupSha256 -or $result.portable -cne $candidate.Data.portableSha256 -or
       $result.single -cne $candidate.Data.singleSha256){throw 'Run the full distribution suite with all verification switches.'}
    $reports=@(Get-ChildItem -LiteralPath $dist.Directory -Filter '*.json' -File|Where-Object Name -ne 'distribution.json')
    Confirm-CogFileList $result.results (Get-CogFileList $dist.Directory $reports) 'distribution test report'
    $counts=[ordered]@{distribution=Test-CogCheckList $result.checks 'distribution'}
    $windows=[ordered]@{}
    foreach($kind in 'Setup','Portable','Single'){
        $window=Read-CogReport $dist.Directory "$kind-window.json"
        $total=Test-CogCheckList $window.checks "$kind GUI"
        if($kind -eq 'Single'){
            if(!$window.isolatedFirstStart -or !$window.programming -or !$window.reducedRights -or $window.cachedDownloads){
                throw 'Repeat the isolated first start with network downloads, programming goal and reduced rights.'
            }
        }elseif(!$window.machinePath){throw 'Setup and portable launches require the reduced machine PATH.'}
        $windows[$kind]=[ordered]@{checks=$total;firstWindowMs=$window.windowMs;readyMs=$window.cliReadyMs}
    }
    $ui=Read-CogReport $dist.Directory 'installed-ui.json'
    $offline=Read-CogReport $dist.Directory 'offline-ui.json'
    $core=Read-CogReport $dist.Directory 'COG.Tests.json'
    $checks=Read-CogReport $dist.Directory 'COG.InstallTests.json'
    $live=Read-CogReport $dist.Directory 'COG.LiveTests.json'
    if($ui.failures -ne 0 -or $core.failures -ne 0 -or !$checks.checks -or $checks.checks -ne $checks.passed.Count){
        throw 'Missing or failed installed regression evidence.'
    }
    $counts.installedWpf=Test-CogCheckList $ui.checks 'installed WPF'
    $counts.networkFixture=Test-CogCheckList $offline.checks 'installed network fixture'
    if($offline.failures -ne 0 -or $counts.networkFixture -lt 13){throw 'Incomplete WPF setup failure tests.'}
    $counts.core=Test-CogCheckList $core.results 'core'
    $counts.isolated=$checks.checks
    $counts.liveCli=0
    $cli=[ordered]@{}
    foreach($v in '0.169.0','0.177.4','0.178.0'){
        $set=@($live.reports|Where-Object Version -eq $v)
        if($set.Count -ne 1 -or $set[0].checks -notcontains 'Resume keeps the original ID and fork creates a separate ID' -or
           ($v -ne '0.169.0' -and !($set[0].checks -match '^MXC exact write'))){throw "Incomplete live validation for $v"}
        $cli[$v]=$set[0].checks.Count
        $counts.liveCli+=$cli[$v]
    }
    $external=[ordered]@{}
    foreach($group in 'Catalog','Languages','Suppliers','Core','Desktop','Java','Mobile','Rust','LanguagesInstall','Flutter','Workstation'){
        $sample=Find-CogPassedReport "packages-$group-*" 'result.json'
        $tested=Read-CogReport $sample.Directory 'tests.json'
        if($sample.Result.group -ne $group -or $sample.Result.report -cne (Get-CogFileDigest (Join-Path $sample.Directory 'tests.json')) -or
            $tested.checks -ne $sample.Result.checks -or !$tested.checks -or $tested.checks -ne $tested.passed.Count){
            throw "Incomplete evidence in $group."
        }
        $external[$group]=$tested.checks
        if($group -eq 'Workstation'){
            if((Get-CogFileDigest (Join-Path $sample.Directory 'matrix.json')) -cne $sample.Result.matrix){throw 'Workload data changed.'}
            $matrix=@(Read-CogReport $sample.Directory 'matrix.json')
            foreach($id in 'codex','node','git','python','cl','dotnet','java','kotlin','gradle','rustc','cargo','cmake','ninja',
                'go','dart','flutter','ndk','android-sdk','nvcc','sqlite','gcc'){
                $row=@($matrix|Where-Object id -eq $id)
                if($row.Count -ne 1 -or $row[0].status -ne 'Verified'){throw "Missing workload $id"}
                $null=Test-CogCheckList $row[0].checks "$id workload"
            }
        }
    }
    $summary=[ordered]@{
        product='COG 3.0.0';platform='Windows x64';independentCompanion=$true;unsigned=$true
        build=$candidate.Id;builtUtc=$candidate.Data.utc;payloadFiles=$candidate.Data.payloadCount
        verification='Local, before publication. Download verification follows publication.'
        automatedChecks=$counts;windows=$windows;codexCli=$cli;packageAndWorkstationChecks=$external
        workloadCount=$matrix.Count;workloadSteps=@($matrix.checks).Count
        cleanMachine='Restricted PATH, private tools and standard rights on an existing workstation. No clean OS VM.'
        authentication='Test profile, no account enrollment or paid model traffic.'
        limitations='See VERIFICATION.md and COMPATIBILITY.md.'
    }
    $summary|ConvertTo-Json -Depth 7
    if($SummaryOnly){return}
    $commit=git rev-parse --verify HEAD
    if($LASTEXITCODE -ne 0 -or $commit -cnotmatch '^[0-9a-f]{40,64}$'){throw 'Cannot determine committed source.'}
    $dirty=git status --porcelain --untracked-files=all
    if($LASTEXITCODE -ne 0 -or $dirty){throw 'Commit and audit the intended changes before release assembly.'}
    & (Join-Path $PSScriptRoot 'audit-publication.ps1')
    & (Join-Path $PSHOME 'pwsh.exe') -NoProfile -File (Join-Path $PSScriptRoot 'export-providers.ps1') -Core (Join-Path $candidate.Payload 'COG.Core.dll') -Verify
    if($LASTEXITCODE -ne 0){throw 'Provider catalog mismatch.'}
    $delivery=Join-Path $candidate.Folder 'verified'
    if(Test-Path -LiteralPath $delivery){throw 'A verified directory already exists. No files replaced.'}
    $private=(New-Item -ItemType Directory -Path (Join-Path $candidate.Folder ('assembly-'+[guid]::NewGuid().ToString('N')))).FullName
    $archive=Join-Path $private 'COG-Source-3.0.0.zip'
    git -c core.autocrlf=false archive --format=zip --prefix=COG-3.0.0/ --output=$archive $commit
    if($LASTEXITCODE -ne 0){throw 'Source archive creation failed.'}
    $summary.commit=$commit
    $summary.sourceFiles=Confirm-CogSourceArchive $archive $commit
    foreach($pair in $candidate.Files.GetEnumerator()){
        $output=Join-Path $private $pair.Key
        Copy-Item -LiteralPath (Join-Path $candidate.Release $pair.Key) -Destination $output
        if((Get-CogFileDigest $output) -cne $pair.Value){throw 'Package hash changed during assembly.'}
    }
    foreach($name in 'ENGINEERING-REPORT','INSTALLATION','RELEASE-NOTES','COMPATIBILITY','VERIFICATION','THIRD-PARTY-NOTICES',
        'RECOVERY','TROUBLESHOOTING','PROVIDERS','UNIVERSAL-DEVELOPMENT-CENTER','SECURITY'){
        $file=$name+'.md'
        $content=[IO.File]::ReadAllText((Join-Path $root 'docs' $file))
        # Resolve local guide links when the Markdown is downloaded as a separate attachment.
        $base="https://github.com/chatgptopenaiagi/COG/blob/$commit/docs/"
        $content=$content -replace '\]\((?![a-zA-Z]+:|#|/)([a-zA-Z0-9_./#-]+)\)',(']('+$base+'$1)')
        [IO.File]::WriteAllText((Join-Path $private $file),$content,[Text.UTF8Encoding]::new($false))
    }
    $summary |ConvertTo-Json -Depth 7|Set-Content -LiteralPath (Join-Path $private 'PUBLICATION-VERIFICATION.json') -Encoding utf8NoBOM
    $files=Get-CogFileList $private (Get-ChildItem -LiteralPath $private -File)
    $files|ForEach-Object {$_.sha256+'  '+$_.name}|Set-Content -LiteralPath (Join-Path $private 'SHA256SUMS.txt') -Encoding utf8NoBOM
    if((Read-CogCandidate $root $RunName).Id -cne $candidate.Id -or (git rev-parse HEAD) -cne $commit -or (git status --porcelain --untracked-files=all)){
        throw 'Inputs changed during assembly. Inspect the private output before continuing.'
    }
    if((Resolve-Path -LiteralPath $private).Path -ne [IO.Path]::GetFullPath($private) -or
       [IO.Path]::GetDirectoryName($private) -ne $candidate.Folder -or
       (Get-Item -LiteralPath $private).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
       [IO.Path]::GetFullPath($delivery) -ne [IO.Path]::Combine($candidate.Folder,'verified') -or
       (Test-Path -LiteralPath $delivery)){throw 'Unexpected delivery location. No files replaced.'}
    [IO.Directory]::Move($private,$delivery)
    Write-Output "Validated $($files.Count) assets plus the checksum manifest at artifacts/$RunName/verified"
}finally{Pop-Location}
