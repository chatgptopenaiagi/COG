# Recovery center

Every recovery begins with a diagnosis and a preview. No recipe runs because Beginner Mode is enabled. Settings repairs require approval, create an encrypted backup where a file exists, perform a narrow write, verify afterward and restore previous bytes on verification failure when no concurrent change occurred. A stale preview is rejected. Authentication actions remain interactive and cannot be rolled back by importing credentials.

| Problem | Authorized action | Verification / rollback |
|---|---|---|
| Missing Codex PATH entry | Select an absolute verified Codex executable in COG | Official version command; settings rollback. Global PATH unchanged. |
| Wrong PowerShell | Select PowerShell 7.7+ | Execute version probe; settings rollback. |
| Missing/outdated wrapper | Select a verified native Codex executable, bypassing the wrapper | Official version command; original wrapper untouched. |
| Expired login | Native official device authentication | Official status in the same home. No automatic retries or credential rollback. |
| Invalid browser path | Select Chromium and confirm Ungoogled build | File/product validation; explicit browser opening tests launch. Settings rollback. |
| GitHub login unavailable | Visible official `gh auth login --hostname github.com --web` using configured Chromium | User clicks Verify GitHub status afterward. Existing connected accounts are preserved. |
| Conflicting Codex installations | Choose the executable COG should use | Version probe and saved selection; no uninstall. |
| Unavailable configuration home | Select accessible home or create the selected missing directory | Readability and saved selection; remove only a newly created empty directory on failed recovery. |
| Damaged COG settings | Save validated COG preferences | Malformed bytes receive an encrypted backup before replacement. Restore prior valid backup from SETTINGS. |
| Interrupted startup | Load in-memory defaults if needed, validate settings, acknowledge interruption | New checks and clean-close marker. Missing binaries require the verified installer; no automatic reinstall. |

Settings backups preserve only COG preferences, not Codex credentials. They are tied to the current Windows account and limited to ten files. Reinstating malformed settings is possible as automatic rollback to preserve exact prior bytes, but does not resolve the original configuration problem. A failed recovery reports that distinction.


Workspace permissions: when the requested workspace-write context is effectively read-only, review the MXC recovery preview. It tests a disposable local fixture and requires exact output before saving a COG-only per-command backend preference. Unsupported systems fail safely. No global Codex configuration or Windows setup is changed. See [investigation](WORKSPACE-PERMISSIONS.md).
