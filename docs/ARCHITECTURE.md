# Architecture

COG remains a native WPF executable plus COG.Core. See [Guardian decisions](GUARDIAN-DECISIONS.md).

- **COG.UI:** nine navigation destinations, shared Beginner/Expert session, light/dark resources, async actions and explicit confirmations.
- **COG.Core:** settings snapshots, bounded discovery, quoted process arguments, per-profile storage and Windows process jobs.
- **COG.Authentication:** official CLI state machine, streaming ANSI/code parser, ephemeral WPF code display, guarded clipboard and current-user named-pipe terminal fallback.
- **COG.Guardian:** bounded read-only checks, deterministic diagnosis from snapshots, non-overlap gate, opt-in polling and explicit online repository checks.
- **COG.Recovery:** eleven recipes, immutable plans, stale-state rejection, encrypted backups, scoped writes, verification and rollback.
- **COG.Vault:** existing current-user DPAPI format, private directory ACL, explicit reveal/copy/backup/restore; no OAuth imports.
- **COG.Diagnostics:** typed timestamp/category/outcome history, bounded retention, sanitized projection for JSON export.
- **COG.Integrations:** PowerShell 7.7+, official Codex, configured Chromium, Git and GitHub CLI.

Hidden probes and device login are assigned private Windows jobs that terminate child processes when closed. Visible user terminals are independent and survive closing COG. No arbitrary shell command field is exposed. Executable paths remain user controlled and are validated by supported version commands and metadata.

The application uses a .NET 10 Windows target with SDK 11.0.100 and self-contained runtime 10.0.15. .NET 10 is an active LTS release under the [official support policy](https://dotnet.microsoft.com/en-us/platform/support/policy).

