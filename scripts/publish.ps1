param([switch]$InteractiveLoginAccepted)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
if(!$InteractiveLoginAccepted){throw 'Release blocked: complete and record the interactive login acceptance test first.'}
if(!(Select-String -Path docs/TEST-RESULTS.md -Pattern '^Interactive login acceptance: PASS$' -Quiet)){throw 'TEST-RESULTS.md must contain recorded interactive acceptance.'}
if(git status --porcelain){throw 'Commit the verified source and reports before publication.'}
& "$PSScriptRoot\audit-publication.ps1"
$expected=(Get-Content artifacts/release/SHA256SUMS.txt).Split(' ')[0]
if((Get-FileHash artifacts/release/COG-Setup.exe).Hash -ne $expected){throw 'Installer hash does not match.'}
$report=Get-Content artifacts/core-tests.json -Raw|ConvertFrom-Json
if($report.failures -ne 0){throw 'Core tests failed.'}
foreach($name in @('gui-tests.json','installed-gui-tests.json','installer-tests.json','publication-audit-tests.json')){
    $report=Get-Content (Join-Path artifacts $name) -Raw|ConvertFrom-Json
    if(!$report.checks -or @($report.checks|Where-Object{!$_.passed}).Count){throw "Failed or missing report: $name"}
}
if((Get-Content artifacts/installer-tests.json -Raw|ConvertFrom-Json).setupSha256 -ne $expected){throw 'Installer was rebuilt after its installation test.'}
# No overwrite/force path: this script expects a new repository and a new release.
gh repo create chatgptopenaiagi/COG --public --source . --remote origin --push --description 'COG — native Windows manager for the official Codex CLI, Chromium login and a DPAPI vault'
if($LASTEXITCODE -ne 0){throw 'Repository creation/push failed; inspect remote state before retrying.'}
gh release create v1.0.0 artifacts/release/COG-Setup.exe artifacts/release/SHA256SUMS.txt --repo chatgptopenaiagi/COG --target main --title 'COG 1.0.0' --notes-file docs/RELEASE-NOTES.md
if($LASTEXITCODE -ne 0){throw 'Release publication failed; source repository may already exist.'}
