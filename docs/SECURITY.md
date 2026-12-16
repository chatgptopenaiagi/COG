# Security and privacy

COG is an independent desktop companion. Use your regular Windows account and choose projects and tools you trust. COG is not a security sandbox. Compilers, installers and terminals can use the rights of their Windows user.

## Download and updates

The Windows files for this release are **unsigned**. Compare their SHA-256 digests with `SHA256SUMS.txt` on the [original release page](https://github.com/chatgptopenaiagi/COG/releases/tag/v3.0.0). A matching hash helps detect a damaged or different file. It cannot independently establish publisher identity if the release and its manifest were both replaced. Keep Windows security protections enabled.

COG prefers verified local programs. It checks supported installation layouts, publishers, package metadata, known wrapper formats, private receipts or an explicit file review. General discovery can show a candidate without running it. If you see a request to approve an unfamiliar program, verify the source first. A local file fingerprint identifies bytes. It does not certify the author. A previously approved custom launcher has to match its recorded digest before COG uses that approval again.

For private setup, the [installation guide](INSTALLATION.md) lists the evidence used for each channel. COG checks payloads before running them, rejects unsupported archive destinations and tests staged runtimes before switching the active version. A provider checksum and a signature have different trust properties. Publisher infrastructure, operating-system trust, local package metadata and the integrity of the current user's environment are part of the trust boundary.

External installers, PATH registration, persistent Codex guidance and IDE integration have separate consent and recovery steps. COG checks for relevant processes before updates and removal. Process discovery cannot guarantee that no application starts after a check. Save your work and let sessions finish before an installation change.

## Authentication and credentials

- Use [official Codex sign-in](https://learn.chatgpt.com/docs/auth). COG checks the selected CLI's supported login status operation. It does not open or export `auth.json`, read browser cookies, scrape an authenticated browser or duplicate the CLI's credential store.
- A device code is sensitive. Use it only on the official page for an attempt you started. The optional code viewer uses a current-user pipe. Avoid the viewer while sharing your screen. See the [authentication guide](DEVICE-AUTH.md).
- COG's optional vault retains the v2 format. The complete records, including labels and usernames, are encrypted with [Windows DPAPI](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata) for the current Windows user. Use the same Windows account and computer for restore. A vault backup is ciphertext. There is no password reset or portable plaintext export.
- COG never needs a ChatGPT password. The separate API-key action requires selecting a vault entry and confirming the CLI and home. COG rechecks the launcher, starts the CLI and sends the selected key to standard input. Command previews, arguments and installation records exclude the key.
- Vault reveal is time-limited and requests [Windows capture exclusion](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity). The reveal stays hidden if protection cannot be enabled. Windows cannot guarantee protection from every recorder or an external camera.
- Explicit clipboard actions request [exclusion from history and synchronization](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats). COG clears its own temporary content only if it still matches. Clipboard readers can retain a copy.
- A process already running as you may be able to read memory, access clipboard content, use your DPAPI context or alter a user-owned tool. Protect the Windows session. Keep labels and project names free of secrets.

## Local data and network use

Keep source checkouts and build records outside web server document roots. The repository includes a local [Apache access rule](../.htaccess) for a desktop checkout under a web root. It requests [denial of HTTP access](https://httpd.apache.org/docs/2.4/mod/mod_authz_core.html#reqall) to this directory. Apache has to [allow the override](https://httpd.apache.org/docs/2.4/howto/htaccess.html) for the rule to work. Other web servers can ignore it. Keep deployment and private development files separate.

COG keeps [local preferences and records](CONFIGURATION-FORENSICS.md) under its profile. It does not require telemetry, a hosted model, a Windows service or an uploaded tool registry. Normal scanning and static project analysis work locally. Network checks, sign-in, downloads, release lookups, GitHub operations and external programs can contact their respective providers. Optional startup update checks are controlled in Installation Center.

An approved development test runs programs with disposable inputs. A trusted toolchain can still load its own configuration, tools or extensions. Read project requirements before running project-controlled scripts. COG's development profiles are process-scoped by default. Importing tool locations does not grant execution approval.

**Share only reviewed exports.** The public engineering report uses a restricted projection. A private report can contain personal installation paths and system information. The local inventory, screenshots, command history, browser profiles, crash dumps, configuration backups and raw verification files should stay private. Settings and vault backups are separate. Never place secrets in filenames, tool labels or profile requirements.

## Reporting a problem

Include the COG version, the relevant feature, a small synthetic example and a sanitized diagnostic export. Check the [repository security page](https://github.com/chatgptopenaiagi/COG/security) for private reporting options. If no private channel is listed, request one without describing a sensitive issue publicly. Omit real device codes, keys, tokens, private programs, account identifiers and session data.
