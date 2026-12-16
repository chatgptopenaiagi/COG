# Where COG keeps data

COG uses two separate directories. Your **COG profile** holds the companion's preferences and installation records. Your **Codex home** belongs to the official CLI. Restoring a COG preference does not restore a Codex account, past conversation or global permission policy.

## COG profile

The default root is `%LOCALAPPDATA%\COG`. Starting the executable from another folder, including from the portable ZIP, still uses this profile. For a separate local test profile, launch COG with `--profile` and an absolute directory. This selects COG storage only. Choose a separate Codex home as well if your test requires account isolation.

| Relative location | Information and retention |
|---|---|
| `settings.json` | Readable preferences including selected local paths. Schema 3. Treat this file as personal. |
| `settings-backups` | Timestamped current-user encrypted copies and SHA-256 sidecars. The ten newest v3 copies are retained. Earlier legacy copies are handled separately. |
| `projects.dpapi` | Recent and favorite folders. |
| `vault.dpapi` | COG's separate Windows-protected credential vault. The vault is excluded from settings exports and backups. |
| `capabilities` | Encrypted CLI capability results. COG can rebuild them from a working CLI. |
| `activity.log` and `diagnostics.json` | Timestamps and event names or categories. The activity log rotates at about 256 KB. Diagnostic history retains up to 200 events. |
| `session.running` | COG startup marker. An interruption can leave this file behind. It carries no Codex conversation information. |
| `state` | Private installation receipts, selections, lifecycle history, lock and pending transaction. Keep these records with the installed runtimes. |
| `downloads` and `runtimes` | Content-checked downloads and private tool versions. A selected alternate runtime location can be outside the profile. |
| `development\state.dpapi` and `development\recovery` | Private inventory, measured evidence, profiles and recovery copies. Up to 15 encrypted recovery snapshots are retained. |
| `development\instruments.json` | Refreshable local projection with actual paths and versions. Editing this file cannot authorize tool execution. Keep it private. |

A selected device browser can also create a browser profile under COG's data directory. Browser storage may contain private information. Never attach a whole COG profile to an issue.

### Upgrading

COG interprets settings without a schema number as version 2. Versions 1 and 2 are migrated in memory. An empty or former default home can follow current home resolution. An old Ungoogled Chromium selection is cleared when the executable does not report Chromium. COG preserves the old file until a settings save is authorized. An unknown newer schema or unreadable settings file requires review.

**Export nonsecret settings** includes display, monitoring, terminal and behavior preferences. It omits executable locations, project paths, model and profile text, credentials and installation records. See [recovery](RECOVERY.md) for a field-by-field restore.

## Codex home

When following Codex, COG uses a nonempty `CODEX_HOME` or the Windows user's `.codex` directory. A specific home can be selected in COG for its child processes. An unset environment variable needs no repair. COG examines file or directory presence for known features and treats undocumented internals as opaque. An existing registry can supply discovery hints. COG does not migrate that registry, read Codex authentication secrets, edit SQLite databases or remove database sidecars.

Guardian can compare `config.toml` against the first readable observation for the selected home in this COG run. It reads a maximum of 256,000 bytes for the comparison, hashes the contents and keeps bounded fingerprints in memory. Recognized settings are reported by name. Other differences are grouped without exposing arbitrary keys or values. Large or inaccessible files yield an unavailable comparison. A new baseline cannot identify earlier changes.

A fingerprint difference establishes that bytes changed. It cannot establish who changed them, whether a permission is effective or whether a file is damaged. The CLI can save presentation preferences during ordinary operation. Check the observed behavior in Codex and compare the affected settings privately before considering recovery. COG never restores `config.toml` as part of its own rollback.

The optional [managed instruction section](UNIVERSAL-DEVELOPMENT-CENTER.md) is a separate, previewed edit to a selected `AGENTS.md`. Editor configuration and permanent user PATH registration also have their own approval and recovery flows.

The [version 2 investigation](https://github.com/chatgptopenaiagi/COG/blob/v2.0.0/docs/CONFIGURATION-FORENSICS.md) remains available with the original release. Its observations describe that earlier test environment.
