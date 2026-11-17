param([switch]$CheckOnly,[switch]$Beta)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
function RequireReport([string]$Name,[int]$Minimum){
    $report=Get-Content (Join-Path docs/verification $Name) -Raw|ConvertFrom-Json
    $checks=if($report.results){@($report.results)}else{@($report.checks)}
    if($report.failures -gt 0 -or $checks.Count -lt $Minimum -or @($checks|Where-Object{!$_.passed}).Count){throw "Failed or incomplete report: $Name"}
}
RequireReport 'guardian-core-installed-tests.json' 175
RequireReport 'guardian-ui-installed-tests.json' 65
RequireReport 'guardian-executable-tests.json' 15
RequireReport 'guardian-cross-account-tests.json' 4
RequireReport 'guardian-installer-tests.json' 16
RequireReport 'guardian-final-artifacts.json' 9
RequireReport 'publication-audit-tests.json' 4
RequireReport 'guardian-permission-mxc.json' 3
$preservation=Get-Content docs/verification/guardian-preservation.json -Raw|ConvertFrom-Json
$preservationFailures=@($preservation.checks|Where-Object{!$_.passed})
if($preservationFailures.Count){
    $decision=Get-Content docs/verification/guardian-beta-decision.json -Raw|ConvertFrom-Json
    if(!$Beta -or $preservation.checks.Count -lt 12 -or $preservationFailures.Count -ne 1 -or $preservationFailures[0].name -ne 'Browser settings' -or $decision.status -ne 'OWNER-AUTHORIZED BETA' -or !$decision.acceptedUnresolvedBrowserHashMismatch -or $decision.releaseType -ne 'prerelease'){
        throw 'Preservation gate failed. Only the explicitly owner-accepted browser hash discrepancy is permitted for this beta; other failures remain blockers.'
    }
    Write-Output 'DISCLOSED BETA EXCEPTION: Browser settings byte-comparison remains FAILED. Owner explicitly accepted this unresolved observation for a prerelease only.'
}else{RequireReport 'guardian-preservation.json' 12}
$configurationReview=Get-Content docs/verification/guardian-configuration-review.json -Raw|ConvertFrom-Json
if($configurationReview.releaseBlocked -or $configurationReview.status -ne 'RESOLVED'){throw 'Working Codex configuration change requires attribution before publication. The current configuration will not be restored or replaced automatically.'}
$investigation=Get-Content docs/verification/guardian-config-investigation.json -Raw|ConvertFrom-Json
if(!$investigation.baseline.exactHashMatch -or !$investigation.difference.otherBytesIdentical -or !$investigation.disposition.originalHashMismatchRetained -or $investigation.disposition.restoredOrRewritten -or $investigation.attribution.configurationDamageDemonstrated){throw 'Configuration investigation is incomplete or demonstrates an unresolved problem.'}
$auth=Get-Content docs/verification/guardian-auth-acceptance.json -Raw|ConvertFrom-Json
if($auth.nativeAuthentication.status -ne 'AUTOMATED-VERIFIED' -or !$auth.nativeAuthentication.sameHomeVerified -or !$auth.nativeAuthentication.nativeDialogVerified -or $auth.nativeAuthentication.statusExitCode -ne 0 -or $auth.nativeAuthentication.cliState -ne 'ChatGpt'){throw 'Same-home installed native authentication is not verified.'}
if(!$auth.onboarding.liveModelTaskObserved -or !$auth.preservation.existingCredentialsSettingsVaultInstallationUnchanged -or !$auth.preservation.originalHomeStillAuthenticated -or $auth.preservation.credentialsCopied -or $auth.preservation.credentialsMoved -or $auth.preservation.logoutPerformed){throw 'Onboarding or preservation verification failed.'}
$setup='artifacts/release/COG-Setup-2.0.0-win-x64.exe'
$expected=(Get-FileHash -LiteralPath $setup).Hash.ToLowerInvariant()
$installer=Get-Content docs/verification/guardian-installer-tests.json -Raw|ConvertFrom-Json
$artifact=Get-Content docs/verification/guardian-final-artifacts.json -Raw|ConvertFrom-Json
if($installer.setupSha256.ToLowerInvariant() -ne $expected -or $artifact.setupSha256 -ne $expected -or $installer.installed -or !@($installer.checks|Where-Object{$_.name -eq 'Validation application removed' -and $_.passed}).Count){throw 'Matching installer lifecycle evidence is incomplete.'}
& "$PSScriptRoot\audit-publication.ps1"
if(!$CheckOnly -and (git status --porcelain)){throw 'Commit verified source and evidence before publication.'}
$identity=gh api user --jq .login
if($LASTEXITCODE -ne 0 -or $identity -ne 'chatgptopenaiagi'){throw 'Expected GitHub owner was not verified.'}
$repo=gh repo view chatgptopenaiagi/COG --json nameWithOwner,isPrivate,url|ConvertFrom-Json
if($LASTEXITCODE -ne 0 -or $repo.nameWithOwner -ne 'chatgptopenaiagi/COG' -or $repo.isPrivate){throw 'Expected existing public repository was not verified.'}
$remote=git remote get-url origin
if($LASTEXITCODE -ne 0 -or $remote -notin @('https://github.com/chatgptopenaiagi/COG.git','https://github.com/chatgptopenaiagi/COG','git@github.com:chatgptopenaiagi/COG.git')){throw 'Unexpected origin'}
if($CheckOnly){Write-Output 'PASS mandatory publication preflight with the explicitly disclosed owner-authorized beta exception, when applicable';exit 0}
$head=git rev-parse HEAD
if($LASTEXITCODE -ne 0){throw 'Cannot resolve release source'}
git archive --format=zip --output=artifacts/release/COG-Source-2.0.0.zip HEAD
if($LASTEXITCODE -ne 0){throw 'Source archive failed'}
$sourceHash=(Get-FileHash artifacts/release/COG-Source-2.0.0.zip).Hash.ToLowerInvariant()
@("$expected  COG-Setup-2.0.0-win-x64.exe","$sourceHash  COG-Source-2.0.0.zip")|Set-Content artifacts/release/SHA256SUMS.txt
Copy-Item artifacts/release/SHA256SUMS.txt artifacts/release/SHA256SUMS-2.0.0.txt
# Never force-push or replace the stable release/tag.
git -c credential.helper= -c 'credential.helper=!gh auth git-credential' push --set-upstream origin HEAD:refs/heads/v2-guardian
if($LASTEXITCODE -ne 0){throw 'Development branch publication failed'}
git -c credential.helper= -c 'credential.helper=!gh auth git-credential' push origin HEAD:main
if($LASTEXITCODE -ne 0){throw 'Main could not fast-forward; preserve remote history and inspect before retrying'}
$tag=git rev-parse -q --verify refs/tags/v2.0.0 2>$null
if($LASTEXITCODE -eq 0){if((git rev-list -n 1 v2.0.0) -ne $head){throw 'Existing v2.0.0 tag differs; do not replace it.'}}
else{git tag -a v2.0.0 -m 'COG 2.0.0 Beta | Codex Guardian' $head;if($LASTEXITCODE -ne 0){throw 'Tag creation failed'}}
git -c credential.helper= -c 'credential.helper=!gh auth git-credential' push origin refs/tags/v2.0.0
if($LASTEXITCODE -ne 0){throw 'Tag publication failed'}
$releaseArgs=@('release','create','v2.0.0','artifacts/release/COG-Setup-2.0.0-win-x64.exe','artifacts/release/COG-Source-2.0.0.zip','artifacts/release/SHA256SUMS.txt','docs/ENGINEERING-REPORT.md','docs/INSTALLATION.md','docs/RELEASE-NOTES.md','--repo','chatgptopenaiagi/COG','--verify-tag','--title',$(if($Beta){'COG 2.0.0 Beta | Codex Guardian'}else{'COG 2.0.0 — Guardian Engineering Edition'}),'--notes-file','docs/RELEASE-NOTES.md')
if($Beta){$releaseArgs+='--prerelease'}
& gh @releaseArgs
if($LASTEXITCODE -ne 0){throw 'Release publication failed; inspect remote draft/assets before retrying'}
gh repo view chatgptopenaiagi/COG --json nameWithOwner,isPrivate,url
gh release view v2.0.0 --repo chatgptopenaiagi/COG --json url,isDraft,isPrerelease,targetCommitish,assets
if($LASTEXITCODE -ne 0){throw 'Published release verification failed'}

