param([switch]$CheckOnly)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$auth=Get-Content docs/verification/device-ux-auth-acceptance.json -Raw|ConvertFrom-Json
if($auth.nativeAuthentication.status -ne 'AUTOMATED-VERIFIED' -or !$auth.nativeAuthentication.sameHomeVerified -or !$auth.nativeAuthentication.nativeDialogVerified -or $auth.nativeAuthentication.statusExitCode -ne 0){throw 'Release blocked: installed native browser authentication is NOT YET VERIFIED.'}
if(!$auth.preservation.existingCredentialsSettingsVaultInstallationUnchanged -or !$auth.preservation.originalHomeStillAuthenticated -or $auth.preservation.credentialsCopied -or $auth.preservation.credentialsMoved -or $auth.preservation.logoutPerformed){throw 'Release blocked: preservation verification failed.'}
if(!$CheckOnly -and (git status --porcelain)){throw 'Commit the verified source and reports before publication.'}
& "$PSScriptRoot\audit-publication.ps1"
$checksumLines=@(Get-Content artifacts/release/SHA256SUMS-1.1.0.txt|Where-Object{$_ -match '^[a-fA-F0-9]{64}  COG-Setup-1\.1\.0-win-x64\.exe$'})
if($checksumLines.Count -ne 1){throw 'Missing or ambiguous installer checksum'}
$expected=$checksumLines[0].Split(' ')[0]
if((Get-FileHash artifacts/release/COG-Setup-1.1.0-win-x64.exe).Hash -ne $expected){throw 'Installer hash mismatch'}
$core=Get-Content docs/verification/device-core-installed-tests.json -Raw|ConvertFrom-Json
if($core.failures -ne 0 -or $core.results.Count -ne 94 -or @($core.results|Where-Object{!$_.passed}).Count){throw 'Installed core regression failed or incomplete'}
foreach($name in @('publication-audit-tests.json','device-ui-installed-tests.json','device-ux-installed-gui-tests.json','device-ux-installer-tests.json','device-ux-live-ui.json','device-ux-final-artifacts.json')){
    $report=Get-Content (Join-Path docs/verification $name) -Raw|ConvertFrom-Json
    if(!$report.checks -or @($report.checks|Where-Object{!$_.passed}).Count){throw "Failed or missing report: $name"}
}
$installer=Get-Content docs/verification/device-ux-installer-tests.json -Raw|ConvertFrom-Json
if($installer.setupSha256 -ne $expected -or $installer.installed -or !@($installer.checks|Where-Object{$_.name -eq 'Validation application removed' -and $_.passed}).Count){throw 'Matching installer lifecycle test is incomplete.'}
$artifact=Get-Content docs/verification/device-ux-final-artifacts.json -Raw|ConvertFrom-Json
if($artifact.setupSha256 -ne $expected){throw 'Final artifact verification does not match the installer'}
$identity=gh api user --jq .login
if($LASTEXITCODE -ne 0 -or $identity -ne 'chatgptopenaiagi'){throw 'Expected authenticated GitHub owner was not verified.'}
if($CheckOnly){Write-Output 'PASS All mandatory release preflight checks.';exit 0}
$head=git rev-parse HEAD
if($LASTEXITCODE -ne 0){throw 'Could not resolve release commit.'}
git archive --format=zip --output=artifacts/release/COG-Source-1.1.0.zip HEAD
if($LASTEXITCODE -ne 0){throw 'Source archive failed.'}
$sourceHash=(Get-FileHash artifacts/release/COG-Source-1.1.0.zip).Hash.ToLowerInvariant()
@("$($expected.ToLowerInvariant())  COG-Setup-1.1.0-win-x64.exe","$sourceHash  COG-Source-1.1.0.zip")|Set-Content artifacts/release/SHA256SUMS-1.1.0.txt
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
git -c credential.helper= -c 'credential.helper=!gh auth git-credential' push --set-upstream origin HEAD:main
if($LASTEXITCODE -ne 0){throw 'Source push failed; no force push will be attempted.'}
gh release create v1.1.0 artifacts/release/COG-Setup-1.1.0-win-x64.exe artifacts/release/COG-Source-1.1.0.zip artifacts/release/SHA256SUMS-1.1.0.txt --repo chatgptopenaiagi/COG --target $head --title 'COG 1.1.0' --notes-file docs/RELEASE-NOTES.md
if($LASTEXITCODE -ne 0){throw 'Release publication failed; source repository may already exist.'}
gh repo view chatgptopenaiagi/COG --json nameWithOwner,isPrivate,url
if($LASTEXITCODE -ne 0){throw 'Repository publication verification failed.'}
gh release view v1.1.0 --repo chatgptopenaiagi/COG --json url,isDraft,isPrerelease,targetCommitish,assets
if($LASTEXITCODE -ne 0){throw 'Release publication verification failed.'}
