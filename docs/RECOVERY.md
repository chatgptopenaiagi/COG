# Recovery and rollback

Start with the item that failed. Closing COG leaves independently launched terminals alone. Do not delete the Codex home, reset an account or stop an active coding session to fix local discovery.

| Symptom | First action | What stays intact |
|---|---|---|
| A launcher or PowerShell moved | **Settings → Browse** or **Installation Center → Select existing program** | Other installations and the machine PATH |
| One private tool fails | **Verify installation**, select the item, then **Repair installation** | Verified unrelated components |
| Setup was interrupted | **Advanced configuration → Recover interrupted setup** | Prior selections until the private activation commits |
| A working update needs undoing | Select a retained **previous version** and review the restore | Other managed versions and external programs |
| A COG preference was changed | **Expert → Recovery → Restore selected fields** | Other current preferences |
| A project uses the wrong tools | **Development → Profiles** and clear or restore the selection | Project files, system environment and other projects |
| An IDE or instructions need undoing | Return to the feature that wrote the entry | Unrelated edits and credentials |
| Sign-in is uncertain | **Authentication → Verify status** | Existing authentication until a separate user action |

## COG preferences

COG stores its preferences in `%LOCALAPPDATA%\COG\settings.json`. Loading a supported 2.0 file migrates the values in memory. An invalid Ungoogled Chromium confirmation is cleared. Following the default Codex home honors the current environment. Saving an approved change writes the current schema. A newer unsupported schema must be preserved.

1. Choose **Expert → Recovery → Back up now** before making changes. Saving over existing preferences also creates a backup. Current backups are timestamped, encrypted with Windows current-user DPAPI and accompanied by a SHA-256 checksum over the encrypted file.
2. Select a backup to compare the values. A legacy backup may lack a checksum. Only use one you trust. COG retains the ten most recent 3.0 settings backups and leaves legacy restore points in place.
3. Select only the reviewed fields and choose **Restore selected fields**. COG checks the current settings fingerprint and the source backup again. It refuses stale previews. Related values can be normalized, for example when following the current Codex home or clearing an invalid browser classification.
4. Save and run a fresh check. **Export nonsecret preferences** exports a small list of preferences such as theme, mode and polling. It is not a full account or profile backup.

For a malformed file, use the damaged-settings recovery recipe to save a valid candidate and retain the prior encrypted bytes first. Automatic rollback of a failed settings repair requires the current file still to match COG's write. A prior file that was already damaged remains damaged when restored byte for byte.

## Guided recovery

**Prepare preview** shows the proposed action. Inspect the paths, selected program and scope. Use **Review and apply** only after you recognize them. The recipes cover the CLI selection, shell selection, command wrapper, Codex sign-in, device browser, GitHub sign-in, conflicting CLIs, access to the chosen Codex home, damaged preferences, interrupted startup and Windows workspace access.

Login recipes route to interactive authorization. COG cannot reverse a provider's authentication decision. Selecting a different Codex home does not copy any account. A missing directory can be created only in the reviewed location. [Workspace tests](WORKSPACE-PERMISSIONS.md) use a disposable child folder and save only a verified COG preference.

## Private tool installations

A managed version has a receipt recording its source, paths, version, launcher and tree fingerprints, verification and dependencies. A private installation progresses through discovery, planning, download, verification, staging, installation, configuration, validation, activation and completion. One profile has a single installation writer. Inspect a new plan if another window changed the inventory.

- **Cancel or retry.** A cancelled download can leave a partial file for a supported resume. COG validates the finished bytes. If the server cannot resume safely, retry starts over. **Clear completed downloads** previews verified cache files. It does not remove installed versions or partial transfers.
- **Interrupted setup.** Recovery checks the transaction and the current active receipt. It can discard an unactivated private version, preserve an already committed version or finish a reversible removal. If a folder changed unexpectedly it is preserved for review. A failed operation may require another explicit action.
- **Repair.** COG can correct a missing or incompatible runtime without reinstalling its healthy dependent. A damaged private package is staged and verified in a separate version directory. In a multi-component plan, items completed before a later failure can remain active. Review the history and retry only what still needs work.
- **Restore previous version.** Select the retained receipt. COG checks the full fingerprint, runtime and applicable dependency constraints before changing the active selection. A blocked or missing prior version must first be repaired or reinstalled. Previously started programs keep their own environment.
- **Restore inventory.** This uses the previous protected installation index. The current index is preserved separately. Restoring an index cannot restore absent files. Run verification afterward.
- **Remove private version.** COG checks ownership, running programs, dependencies, registered PATH entries and tree integrity. Remove dependents before their prerequisite. A changed folder is preserved. Removal is permanent once committed and cleaned up. Reinstallation needs a valid publisher package.
- **Undo PATH entry** removes the matching COG registration after preview. It preserves unrelated changes. If someone moved or edited the registration, rescan before making a decision.

Windows-managed and publisher-managed installations can change machine state outside COG. WinGet, Visual Studio Installer, Android SDK tools and Rustup control their own completion and recovery. COG cannot guarantee automatic rollback of those changes. When an external operation is interrupted, inspect the owner first. Then return to COG and verify the component.

## Development evidence, instructions and IDEs

Use **Development → Reports & recovery → Create backup**. Preview the selected backup, then restore profiles and activation or selected locations. Recheck restored locations on this machine. A missing executable, changed fingerprint or altered dependency invalidates earlier assumptions. If protected state is unreadable, keep the preserved copy and use only a verified protected backup. COG does not repair the external reference registry.

To undo a managed `AGENTS.md` section, use **Development → Codex → Restore previous section**. COG checks the markers, backup and current text. It preserves additions outside the managed section. A conflict requires review. For IDEs, close the editor and use **Codex ACP → Restore previous configuration**. COG keeps the generated entry needed for reversal without copying other agents' credentials.

## Credential vault

Use **Credential vault → Encrypted backup** and keep the result in a private location. **Restore encrypted backup** replaces the vault after validation and explicit approval. It preserves a prior encrypted copy when present. This operation is separate from selective settings recovery. It requires the Windows DPAPI context that can decrypt the original. It is not a cross-account transfer method.

COG never backs up or restores Codex login files, session history, active databases, SQLite journals, WAL or SHM files. Avoid taking copies of browser profiles or sharing the local COG data directory. See [Security](SECURITY.md).

## Removing COG

Close COG. Use **Windows Settings → Apps → Installed apps** for the installer edition, or remove only your extracted application files for portable use. Neither removes user projects, Codex sessions, the separate COG profile or privately installed tools. If you also want to remove private tools, undo COG-specific integrations and use the private version controls before uninstalling. Keep any needed encrypted backups.
