$ErrorActionPreference='Stop'
$testRoot=Join-Path ([IO.Path]::GetTempPath()) ('COG-audit-test-'+[Guid]::NewGuid().ToString('N'))
$original=Get-Location
$checks=@()
function Check([string]$Name,[bool]$Passed){$script:checks += [pscustomobject]@{name=$Name;passed=$Passed};Write-Output "$Passed $Name";if(!$Passed){throw $Name}}
function Audit { $script:output = & pwsh -NoProfile -File "$testRoot\scripts\audit-publication.ps1" 2>&1 | Out-String; return $LASTEXITCODE }
try {
    New-Item -ItemType Directory -Path "$testRoot\scripts" | Out-Null
    Copy-Item -LiteralPath "$PSScriptRoot\audit-publication.ps1" -Destination "$testRoot\scripts\audit-publication.ps1"
    Set-Location $testRoot
    git init -q
    git config user.name 'COG synthetic test'
    git config user.email 'test@example.invalid'
    Set-Content sample.txt 'Safe test content'
    git add sample.txt
    Check 'Clean staged source accepted' ((Audit) -eq 0)
    Set-Content sample.txt ('X:'+'\Users\'+'PrivateFixture\Documents\sample')
    git add sample.txt
    Check 'Local profile paths withheld' ((Audit) -ne 0 -and $output.Contains('workstation path'))
    New-Item -ItemType Directory -Path "$testRoot\docs\images" | Out-Null
    Set-Content -LiteralPath 'docs/images/fixture.png' -Value 'Not an image'
    git add docs/images/fixture.png
    Check 'Unexpected screenshot structure rejected' ((Audit) -ne 0 -and $output.Contains('image metadata'))
    git rm -q --cached -- docs/images/fixture.png
    Set-Content sample.txt 'Safe test content'
    git add sample.txt
    Check 'Clean index after removal of unexpected image' ((Audit) -eq 0)
    # Obviously synthetic regex fixture; no usable credential is created or submitted.
    Set-Content sample.txt ('sk-'+('0'*32))
    git add sample.txt
    Set-Content sample.txt 'Clean working tree masks the synthetic staged value'
    Check 'Staged blob audited independently of worktree' ((Audit) -ne 0 -and $output.Contains('Potential secret'))
    git commit -q -m 'Synthetic audit fixture only'
    git add sample.txt
    git commit -q -m 'Remove synthetic audit fixture from current source'
    Check 'Historical blobs are audited' ((Audit) -ne 0 -and $output.Contains('Potential secret'))
    Set-Content auth.json 'Nonsecret prohibited filename fixture'
    git add auth.json
    Check 'Private credential filenames rejected' ((Audit) -ne 0 -and $output.Contains('Prohibited path'))
}
finally {
    Set-Location $original
    $report=Join-Path $PSScriptRoot '..\artifacts\publication-audit-tests.json'
    [pscustomobject]@{dateUtc=[DateTime]::UtcNow.ToString('o');checks=$checks} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $report
    $resolved=[IO.Path]::GetFullPath($testRoot)
    $tempBase=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')+'\'
    if($resolved.StartsWith($tempBase,[StringComparison]::OrdinalIgnoreCase) -and [IO.Path]::GetFileName($resolved).StartsWith('COG-audit-test-')){Remove-Item -LiteralPath $resolved -Recurse -Force}
}
