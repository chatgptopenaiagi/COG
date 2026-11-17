# Security architecture

The original vault format is preserved: all credential records and metadata are encrypted with Windows DPAPI for the current user, and the directory grants that user access. No silent migration occurs. Explicit backups contain ciphertext and are not transferable credentials for another Windows account. Restore validates decryption before replacing the vault and retains the previous ciphertext. Tests use synthetic credentials only, including a separate ordinary local account to verify both ACL denial and DPAPI denial.

COG never collects ChatGPT passwords, reads browser cookies, accesses ChatGPT Desktop private files, imports Codex OAuth tokens, opens Edge for authentication or silently elevates privileges. Official Codex owns its authentication state. API-key login, when explicitly chosen, uses standard input, never command-line secrets.

Device codes remain in memory and a current-user-only named pipe. ANSI/OSC/DCS sequences are removed before recognition. Temporary codes are excluded from activity/history/export; only predefined events persist. Clipboard clearing compares the exact copied value so newer user content is preserved. Other applications and clipboard history can retain copied text, so credential copying requires explicit approval.

Recovery backups are encrypted, including malformed settings bytes. Writes use same-directory atomic replacement. Plans are invalidated if the settings fingerprint changes. No automatic credential export, global PATH rewrite, package reinstall, uninstallation or secret migration is performed.

Diagnostics never persist raw process output, arbitrary descriptions, environment secret values or browser profiles. Export contains a safe projection of check identifiers and statuses. Git history, staged blobs and artifacts are scanned before release; publication excludes private test homes, profiles, encrypted vaults, logs and authentication files.

Bounded process output, deadlines, Windows job lifetime controls and login/check gates limit hangs and overlap. Guardian only checks relevant tools, selected paths and COG's own installation registration. Browser and repository network actions require explicit selection.

Limits: DPAPI does not protect against malicious code already running as the same user or a compromised administrator. The installer is unsigned. Automated tests and source scanning are not independent security certification. Ungoogled distribution identity requires operator confirmation. Private settings and paths should still be treated carefully when sharing screenshots.
