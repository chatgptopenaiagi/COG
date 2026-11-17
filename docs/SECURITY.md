# Security architecture

## Trust boundaries

COG trusts Windows user isolation, DPAPI, and the executables explicitly selected by the user or discovered locally. Successful version output verifies operational compatibility, not cryptographic publisher provenance. A malicious executable on PATH can spoof version output; users must maintain trusted installations and directories.

The vault uses `CryptProtectData` with UI forbidden and without `CRYPTPROTECT_LOCAL_MACHINE`: it is scoped to the Windows user. All entry fields are serialized in memory and encrypted before any filesystem write. Decryption failures preserve the original vault. Writes use a same-directory temporary ciphertext file and atomic replacement. Directory ACLs restrict access to the creating user. DPAPI buffers and serialized plaintext byte arrays are zeroed after use.

Managed strings temporarily hold secrets during entry, decryption, reveal, copy, and standard-input transfer. .NET cannot guarantee erasure of immutable strings; this is not protection against malware running as the same user, debuggers, administrators, memory scraping, or OS-managed process dumps. COG creates no crash dumps or telemetry and records no exception text containing input data.

## Authentication

- ChatGPT authentication uses official Codex browser/device authorization only.
- COG never asks for the ChatGPT password or automates password entry.
- COG never reads browser cookies, existing profiles or OAuth tokens. In 1.1.0 it parses the current temporary device code from official CLI output solely for native display and explicit clipboard copying.
- COG never reads or writes Codex `auth.json`; the official CLI may change its credentials only after an explicit login confirmation.
- An OpenAI API key is transferred only to the selected Codex process via standard input after confirmation. It is never in a command line, settings file, or log. Subprocess output for that operation is drained and discarded.
- GitHub status uses `gh --version` and `gh auth status`; only account identity and status are retained. Tokens are not imported into the vault or logged.

## Browser protections

Only existing `chrome.exe` files whose product metadata says Chromium are accepted. The user must attest that their build is Ungoogled Chromium. COG has no Edge path, browser-install operation, extension installer, certificate bypass, or security-warning bypass. Standard login requires an exact HTTPS executable match. COG does not change registry associations.

Chromium itself may store its own cookies in the separate profile during interactive authorization. COG does not inspect, copy, or repurpose those cookies. Browser data is excluded from source control and release packaging.

## Explicit actions and retention

Secrets are masked by default. Reveal lasts at most 15 seconds while COG has focus. Clipboard contents clear after 30 seconds if they still match; clipboard history/synchronization and other apps can retain copied data. Replace and delete require confirmation. Deletion removes an entry from the active encrypted file; it does not promise forensic erasure of storage, backups, or filesystem snapshots.

The app is single-instance per Windows SID. Full access requires checkbox selection and a launch confirmation and does not bypass Codex approval prompts or request elevation. Running COG from an already-elevated parent can inherit that parent's permissions; COG does not silently request them.

Uninstall retains the user's vault, browser profile, settings, and Codex credentials. Manual deletion of retained COG data is the user's decision. No recovery key is provided; losing the Windows profile can make a vault unrecoverable.

## Release controls

The repository excludes build directories, vault files, `auth.json`, browser profiles, environment files and private signing keys. The publication audit reads immutable staged Git blobs and every committed tree for secret patterns and prohibited paths. Cleaning a working file or a later commit cannot hide a forbidden staged or historical value. Synthetic regression fixtures are created only in a temporary, disconnected repository and are removed after testing. Only the self-contained publish directory is packaged, not user data. This release is unsigned; no signing certificate was available. Windows may display a publisher/reputation warning. Verify the provided SHA-256 and do not bypass organizational policy.

Native device codes are never written to logs, settings, vault, temporary scripts or command arguments. The optional terminal receives allowlisted state and the code over a random, current-user-only named pipe. Output parsing is bounded; arbitrary CLI output is discarded. Codes and clipboard ownership are cleared on completion/cancellation/expiry. Clipboard history and managed-memory limitations still apply. The real installed-flow test checked that its temporary code was absent from activity logs, settings, staged changes and Git history; only sanitized booleans were saved.

Mission 03 retains the original Codex home, COG settings, installed files and browser profile. Fresh authorization runs in the pre-existing isolated test home with `cli_auth_credentials_store="file"`, also used by its status probe, so the test cannot silently replace credentials through a shared keyring. A new Chromium profile is used. Private local preservation baselines contain only paths, existence flags and integrity hashes; no credential contents are copied. Public evidence contains only equality results and sanitized status. Human-confirmed application acceptance and automatically verified isolated status are separate required fields in the publication gate.
