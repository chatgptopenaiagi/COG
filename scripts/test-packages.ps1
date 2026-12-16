#requires -Version 7.4
# Optional real publisher and workstation tests. Run only on an equipped
# validation machine. No licenses accepted here, no machine installation.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9-]{0,40}$')][string]$RunName,
    [Parameter(Mandatory)][ValidateSet('Catalog','Languages','Suppliers','Core','Desktop','Java',
        'Mobile','Rust','LanguagesInstall','Flutter','Workstation','All')][string[]]$Group
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Candidate.ps1')
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$candidate=Read-CogCandidate $root $RunName
$tasks=[ordered]@{
    'Catalog'=@('--catalog','--download')
    'Languages'=@('--languages','--download')
    'Suppliers'=@('--suppliers')
    'Core'=@('--packages','--verify-removal')
    'Desktop'=@('--optional','--only','PowerShell,Git,GitHub,CMake,Ninja','--verify-removal')
    'Java'=@('--optional','--only','Java,Kotlin,Gradle','--separate-location','--verify-removal')
    'Mobile'=@('--optional','--only','Android,Dart','--verify-removal')
    'Rust'=@('--optional','--only','Rust','--with-compiler','--verify-removal')
    'LanguagesInstall'=@('--optional','--only','Python,Go,Sqlite,DotNet','--verify-removal')
    'Flutter'=@('--optional','--only','Flutter','--separate-location','--verify-removal')
    'Workstation'=@('--workstation','--lab','--rust-android')
}
$runner=[IO.Directory]::CreateTempSubdirectory('COG-package-tests-').FullName
$source=Join-Path $candidate.Folder 'harness\COG.InstallTests'
foreach($file in @(Get-ChildItem -LiteralPath $source -File).FullName+@(
    (Join-Path $candidate.Payload 'COG.Core.dll'),
    (Join-Path $candidate.Payload 'BouncyCastle.Cryptography.dll'))){
    $local=Join-Path $runner ([IO.Path]::GetFileName($file))
    Copy-Item -LiteralPath $file -Destination $local
    if((Get-CogFileDigest $local) -cne (Get-CogFileDigest $file)){throw 'The isolated package runner changed.'}
}
$exe=Join-Path $runner 'COG.InstallTests.exe'
Push-Location $root
try {
    foreach($name in $tasks.Keys){
        if($name -notin $Group -and 'All' -notin $Group){continue}
        $key=[guid]::NewGuid().ToString('N')
        $output=(New-Item -ItemType Directory -Path (Join-Path $candidate.Evidence "packages-$name-$key")).FullName
        $options=$tasks[$name]
        $matrix=Join-Path $output 'matrix.json'
        $report=Join-Path $output 'tests.json'
        if($name -eq 'Workstation'){$options+=@('--matrix',$matrix)}
        $options+=@('--evidence',$report)
        $started=[datetime]::UtcNow
        $passed=$false
        $hash=$null
        $matrixHash=$null
        $count=0
        try{
            Write-Output "Running $name against the distributed COG.Core assembly"
            & $exe @options
            if($LASTEXITCODE -ne 0){throw "The $name validation process failed."}
            $tests=Get-Content -LiteralPath $report -Raw|ConvertFrom-Json
            if(!$tests.checks -or $tests.checks -ne $tests.passed.Count){throw 'Test evidence is incomplete.'}
            if($name -eq 'Workstation'){
                $rows=@(Get-Content -LiteralPath $matrix -Raw|ConvertFrom-Json)
                foreach($row in $rows){
                    if($row.status -ne 'Verified' -or !$row.checks.Count -or @($row.checks|Where-Object {!$_.Passed}).Count){
                        throw "Unverified workload $($row.id)"
                    }
                }
                $matrixHash=Get-CogFileDigest $matrix
            }
            $count=$tests.checks
            $hash=Get-CogFileDigest $report
            if((Read-CogCandidate $root $RunName).Id -cne $candidate.Id){throw 'Candidate changed during package verification.'}
            $passed=$true
        }
        finally{
            [pscustomobject]@{
                candidate=$candidate.Id;group=$name;started=$started.ToString('o');utc=[datetime]::UtcNow.ToString('o')
                passed=$passed;checks=$count;report=$hash;matrix=$matrixHash
            }|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $output 'result.json') -Encoding utf8NoBOM
            Write-Output "Saved $name verification record $key"
        }
    }
}finally{Pop-Location}
