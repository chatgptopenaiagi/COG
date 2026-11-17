param([switch]$CheckOnly)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$acceptance=Get-Content docs/verification/auth-acceptance.json -Raw|ConvertFrom-Json
if($acceptance.realWorldAcceptance.status -ne 'USER-CONFIRMED' -or $acceptance.realWorldAcceptance.result -ne 'SUCCESSFUL'){throw 'Release blocked: record the user-confirmed COG acceptance separately.'}
if($acceptance.isolatedHomeAuthentication.status -ne 'AUTOMATED-VERIFIED' -or !$acceptance.isolatedHomeAuthentication.sameHomeVerified -or $acceptance.isolatedHomeAuthentication.lastObservedState -ne 'ChatGpt' -or $acceptance.isolatedHomeAuthentication.exitCode -ne 0){throw 'Release blocked: mandatory isolated-home authentication is NOT YET VERIFIED.'}
if(!$acceptance.preservation.originalFilesUnchanged -or $acceptance.preservation.existingCredentialsCopied -or $acceptance.preservation.existingCredentialsMoved -or $acceptance.preservation.logoutPerformed -or $acceptance.preservation.reinstalled){throw 'Release blocked: preservation checks did not pass.'}
if(!$CheckOnly -and (git status --porcelain)){throw 'Commit the verified source and reports before publication.'}
& "$PSScriptRoot\audit-publication.ps1"
$checksumLines=@(Get-Content artifacts/release/SHA256SUMS.txt|Where-Object{$_ -match '^[a-fA-F0-9]{64}  COG-Setup\.exe$'})
if($checksumLines.Count -ne 1){throw 'Missing or ambiguous installer checksum'}
$expected=$checksumLines[0].Split(' ')[0]
if((Get-FileHash artifacts/release/COG-Setup.exe).Hash -ne $expected){throw 'Installer hash does not match.'}
$report=Get-Content docs/verification/core-tests.json -Raw|ConvertFrom-Json
if($report.failures -ne 0 -or $report.results.Count -ne 48 -or @($report.results|Where-Object{!$_.passed}).Count){throw 'Core tests failed or are incomplete.'}
foreach($name in @('gui-tests.json','installed-gui-tests.json','installer-tests.json','publication-audit-tests.json','mission03-installed-gui-tests.json','final-artifact-verification.json')){
    $report=Get-Content (Join-Path docs/verification $name) -Raw|ConvertFrom-Json
    if(!$report.checks -or @($report.checks|Where-Object{!$_.passed}).Count){throw "Failed or missing report: $name"}
}
if((Get-Content docs/verification/installer-tests.json -Raw|ConvertFrom-Json).setupSha256 -ne $expected){throw 'Installer was rebuilt after its installation test.'}
if((Get-Content docs/verification/final-artifact-verification.json -Raw|ConvertFrom-Json).setupSha256 -ne $expected){throw 'Final verification does not match the installer.'}
$identity=gh api user --jq .login
if($LASTEXITCODE -ne 0 -or $identity -ne 'chatgptopenaiagi'){throw 'Expected authenticated GitHub owner was not verified.'}
if($CheckOnly){Write-Output 'PASS All mandatory release preflight checks.';exit 0}
$head=git rev-parse HEAD
if($LASTEXITCODE -ne 0){throw 'Could not resolve release commit.'}
git archive --format=zip --output=artifacts/release/COG-Source.zip HEAD
if($LASTEXITCODE -ne 0){throw 'Source archive failed.'}
$sourceHash=(Get-FileHash artifacts/release/COG-Source.zip).Hash.ToLowerInvariant()
@("$($expected.ToLowerInvariant())  COG-Setup.exe","$sourceHash  COG-Source.zip")|Set-Content artifacts/release/SHA256SUMS.txt
$repoResult=gh api repos/chatgptopenaiagi/COG 2>&1
$repoExit=$LASTEXITCODE
if($repoExit -ne 0){
    if(($repoResult -join "`n") -notmatch 'HTTP 404'){throw 'Repository lookup failed; do not infer absence from a network error.'}
    gh repo create chatgptopenaiagi/COG --public --source . --remote origin --description 'COG - native Windows manager for the official Codex CLI, Chromium login and a DPAPI vault'
    if($LASTEXITCODE -ne 0){throw 'Repository creation failed; inspect remote state before retrying.'}
}else{
    $repo=($repoResult -join "`n")|ConvertFrom-Json
    if($repo.full_name -ne 'chatgptopenaiagi/COG' -or $repo.private){throw 'Existing repository does not match the authorized public target.'}
    $remote=git remote get-url origin 2>$null
    if($LASTEXITCODE -ne 0){git remote add origin https://github.com/chatgptopenaiagi/COG.git;if($LASTEXITCODE -ne 0){throw 'Cannot add origin'}}
}
$remote=git remote get-url origin
if($LASTEXITCODE -ne 0 -or $remote -notin @('https://github.com/chatgptopenaiagi/COG.git','https://github.com/chatgptopenaiagi/COG','git@github.com:chatgptopenaiagi/COG.git')){throw 'Unexpected origin; refusing to push.'}
git push --set-upstream origin HEAD:main
if($LASTEXITCODE -ne 0){throw 'Source push failed; no force push will be attempted.'}
gh release create v1.0.0 artifacts/release/COG-Setup.exe artifacts/release/COG-Source.zip artifacts/release/SHA256SUMS.txt --repo chatgptopenaiagi/COG --target $head --title 'COG 1.0.0' --notes-file docs/RELEASE-NOTES.md
if($LASTEXITCODE -ne 0){throw 'Release publication failed; source repository may already exist.'}
gh repo view chatgptopenaiagi/COG --json nameWithOwner,isPrivate,url
if($LASTEXITCODE -ne 0){throw 'Repository publication verification failed.'}
gh release view v1.0.0 --repo chatgptopenaiagi/COG --json url,isDraft,isPrerelease,targetCommitish,assets
if($LASTEXITCODE -ne 0){throw 'Release publication verification failed.'}
