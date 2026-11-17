# COG 2.0.0 Beta | Codex Guardian

**BETA SOFTWARE: Some issues remain under investigation.**

This experimental, substantially tested Windows application extends COG with Beginner and Expert modes, native Guardian diagnostics, eleven controlled recovery recipes, encrypted settings backup/restoration, credential-vault controls and sanitized diagnostic exports. It uses the official Codex CLI independently of ChatGPT Desktop.

## Verified capabilities

- 175 installed core checks and 65 installed native GUI checks passed. The independent GUI rerun verified visible sanitized PowerShell output and timed clipboard clearing.
- Fifteen actual-executable checks verified native launch, navigation, action confirmation, visible Codex/PowerShell operation and responsiveness.
- Existing ChatGPT authentication was recognized through the official CLI in the same authorized test home. A live model task created the expected file with exact contents. Prior browser authorization is USER-CONFIRMED from 1.1.0; fresh human authorization under 2.0 is not claimed.
- Explicit MXC recovery passed direct-CLI and COG exact-file checks. It retains workspace restrictions and changes only a COG per-command preference; no unrestricted fallback or global Codex rewrite is used.
- Four cross-account vault checks, sixteen installer/uninstaller checks, nine artifact checks and four publication-audit self-tests passed. Credentials and vault retained their preservation hashes.
- Guardian explains CONFIGURATION CHANGED without treating every hash change as corruption. It retains no configuration values and never rewrites the observed file.

## Preservation observations and beta decision

The working Codex configuration changed only in the official terminal's model-availability tooltip display counter, from 1 to 3. An in-memory reconstruction matches the original SHA-256 exactly. Official source and local startup/process evidence explain this presentation update associated with a COG-launched terminal. The original mismatch remains recorded; the file was not restored or rewritten.

**Unresolved:** Chromium's existing `Local State` and `Preferences` differ from their original preservation hashes. Their exact historical changed keys and writer have not been established. Evidence does not establish that COG caused the changes. `Secure Preferences` and the Chromium executable matched their baseline. The browser settings byte-comparison remains **FAILED**, not relabeled as passed. No browser profile was reset, replaced or deleted. The owner explicitly accepted this disclosed, noncritical observation for a **prerelease only**. All other mandatory publication gates remain enforced.

The earlier default-backend workspace tests remain failed controls: exit 0 without the required file was not success. The explicit MXC route subsequently passed. An initial concurrent GUI/console run failed; an independent complete rerun passed. An oversized-config exception found during development was corrected and retested.

## Platform and installation

Windows 11 x64, PowerShell 7.7+, official Codex CLI and configured Ungoogled Chromium. Git/GitHub CLI enable GitHub features. WPF targets .NET 10 and includes self-contained runtime 10.0.15, built with SDK 11.0.100. No development scripts are needed to run installed COG.

The per-user installer creates desktop/Start menu shortcuts and an uninstaller. Uninstall preserves user settings, vault, browser data and Codex homes. Stable v1.1.0 and rollback artifacts remain available. The owner's actual installed 1.0.0 application was preserved during engineering.

The installer is unsigned. No SmartScreen approval, independent security certification, independent beginner study or complete accessibility/hardware matrix is claimed. MXC availability depends on Windows capabilities and policy; unsupported recovery fails without a silent fallback. Live GitHub reauthorization and fresh 2.0 human browser authorization were not repeated.

Installer SHA-256: `4cf83fd362cfecb942eb6f5bced4ca3e23875840b3969be13e6012428e65e946`.

See the engineering report and structured verification records for scope and limitations.

A bounded four-minute observation subsequently recorded changes to Local State and Preferences while COG and its GUI harness were absent in all 110 samples. Only sanitized key names were retained. This verifies that later updates can occur without COG; it does not establish the exact original historical changes or erase the original mismatch.
