# Expert guide

Switch the header to EXPERT MODE. This exposes discovered executable versions and paths, active CODEX_HOME, configured credential-store selector, local GitHub account identity, runtime/OS/resource information and relevant environment-variable presence. Secret environment values are withheld. Opening Expert Mode never enables full access.

On CODEX select an existing working directory. Optional model and Codex profile identifiers and `--no-alt-screen` become individual quoted CLI arguments. Preview the exact PowerShell command and home before launch. Normal access uses `workspace-write` with `on-request` approvals. Full access uses `danger-full-access` with the same approval setting after an explicit confirmation; the choice clears after launch or mode change. Windows privileges are never elevated.

Guardian checks are bounded and non-overlapping. Enable periodic checks only if wanted. Repository connectivity is an explicit GITHUB action. Browser launch is an explicit authorization action; passive checks validate the selected executable and confirmation.

Recovery freezes a settings snapshot and fingerprint. If settings change after preview, prepare a new plan. Review the description, exact file/command scope, authorization and verification outcome. Settings backups are encrypted for the current Windows user and limited to ten files. Restore through SETTINGS. COG does not back up or restore Codex-owned OAuth data.

DIAGNOSTICS exports a reproducible sanitized JSON report containing timestamps, check identifiers, categories and outcomes. Export intentionally excludes local paths, identities, arbitrary terminal output and credentials. Local technical details remain available for inspection.

`COG.exe --profile C:\Your\SeparateProfile` selects an isolated COG settings/vault/history/browser directory. Set its Codex home explicitly to isolate authentication. `--device-login --codex-home C:\Your\SeparateCodexHome` is an acceptance/advanced entry point requiring a home different from the normal selected home and uses official file credential storage for that isolated flow.

Workspace permissions are inspected independently from login. If the effective context is read-only despite a workspace-write request, inspect the evidence and choose WorkspacePermissions in Recovery. A verified MXC selection adds only a per-command Windows backend override. It does not modify global Codex configuration or enable full access.
