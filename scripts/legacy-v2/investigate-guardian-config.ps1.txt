# Session-specific forensic verification. Never writes the observed Codex configuration.
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$configuration=Join-Path $env:USERPROFILE '.codex/config.toml'
$initial=Get-Content artifacts/device-ux-install-state.json -Raw|ConvertFrom-Json
$baseline=@($initial.baseline|Where-Object {[IO.Path]::GetFullPath($_.path) -eq [IO.Path]::GetFullPath($configuration)})
if($baseline.Count -ne 1 -or !$baseline[0].exists){throw 'Original preservation fingerprint unavailable.'}
$metadata=Get-Item -LiteralPath $configuration
$currentHash=(Get-FileHash -LiteralPath $configuration).Hash.ToLowerInvariant()
$text=[IO.File]::ReadAllText($configuration)
$pattern='(?m)^("gpt-6\.1-sol"\s*=\s*)3(\s*)$'
$matches=[regex]::Matches($text,$pattern)
if($matches.Count -ne 1){throw 'Configuration has changed again; do not reuse the prior attribution.'}
$candidate=[regex]::Replace($text,$pattern,{param($m) $m.Groups[1].Value+'1'+$m.Groups[2].Value})
$candidateHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($candidate))).ToLowerInvariant()
$verified=$candidateHash -eq $baseline[0].hash.ToLowerInvariant()
$report=[ordered]@{
    dateUtc=[DateTime]::UtcNow.ToString('O');status=if($verified){'VERIFIED CONTENT DIFFERENCE'}else{'UNVERIFIED'}
    current=[ordered]@{path='%USERPROFILE%\.codex\config.toml';sizeBytes=$metadata.Length;creationUtc=$metadata.CreationTimeUtc.ToString('O');modificationUtc=$metadata.LastWriteTimeUtc.ToString('O');sha256=$currentHash}
    baseline=[ordered]@{source='artifacts/device-ux-install-state.json; same fingerprint in initial Guardian installation records';sha256=$baseline[0].hash.ToLowerInvariant();originalByteSnapshotAvailable=$false;reconstruction='In-memory replacement of the single nonsecret tooltip counter, validated against the original SHA-256';reconstructedSizeBytes=[Text.Encoding]::UTF8.GetByteCount($candidate);exactHashMatch=$verified}
    difference=[ordered]@{key='tui.model_availability_nux."gpt-6.1-sol"';before=1;after=3;otherBytesIdentical=$verified;effect='Number of times a model-availability startup tooltip has been shown; does not select the model, authorize a workspace, change sandbox permissions or store authentication.'}
    timeline=@(
        [ordered]@{utc='2026-11-17T11:33:44Z';event='Human validation profile recorded. Its CodexHome selected the existing working home; this was not the separate authentication acceptance home.'},
        [ordered]@{utc='2026-11-17T11:35:15.7610554Z';event='Official Codex TUI initial-frame record';processId=32272;logRecord=73941},
        [ordered]@{utc='2026-11-17T11:36:45.658308Z';event='PowerShell child launched from recorded human-validation COG PID 11716';processId=32580},
        [ordered]@{utc='2026-11-17T11:36:45.931537Z';event='Official Codex child of that PowerShell process';processId=22428},
        [ordered]@{utc='2026-11-17T11:36:51.053042Z';event='Current configuration file modification time'},
        [ordered]@{utc='2026-11-17T11:36:51.0668627Z';event='Same official Codex TUI initial-frame record';processId=22428;logRecord=74282}
    )
    attribution=[ordered]@{conclusion='Official Codex TUI model-availability tooltip counter persistence during interactive terminal startup, associated with the COG human-validation launch; not a COG recovery/configuration write.';evidence='Exact baseline hash reconstruction; read-only Codex local log records; current child process parent chain; saved validation profile and PID; matching official version-tagged source.';confidence='Strong converging evidence; no historical OS file-write audit was captured.';humanActorIdentified=$false;intermediateCounterTwoObserved=$false;recordedCogRecoveryWroteGlobalConfig=$false;unrelatedToCogLaunch=$false;configurationDamageDemonstrated=$false}
    officialSource='https://github.com/openai/codex/blob/rust-v0.169.0/codex-rs/tui/src/app/startup_prompts.rs'
    disposition=[ordered]@{originalHashMismatchRetained=$true;currentConfigurationPreserved=$true;restoredOrRewritten=$false;recoveryNecessary=$false;testIsolationCorrection='GUI acceptance refuses the working Codex home; use the previously authorized separate acceptance home.';publicationGate='Attribution can be resolved with this evidence; all remaining mandatory functional, preservation and security checks still apply.'}
    privacy=[ordered]@{rawConfigurationExported=$false;credentialsReadOrCopied=$false;privateProjectPathsExported=$false;rawEngineeringLogsExported=$false}
}
$report|ConvertTo-Json -Depth 9|Set-Content docs/verification/guardian-config-investigation.json
if(!$verified){throw 'The proposed change does not reproduce the preservation fingerprint.'}
Write-Output 'PASS Exact baseline SHA-256 reproduced in memory by changing only the nonsecret tooltip counter from 3 to 1. Current configuration untouched.'
