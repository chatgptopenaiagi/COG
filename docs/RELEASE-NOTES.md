# COG 3.0.0 • Adaptive Guardian Engineering Edition

COG is an independent Windows 11 x64 companion for the [official OpenAI Codex CLI](https://github.com/openai/codex). OpenAI's CLI runs each session. COG helps you install the tools you need, check a project and decide how to open it.

## Choose a Windows download

| File | Choose it for |
|---|---|
| `COG-3.0.0-win-x64.exe` | One self-contained application you can run directly |
| `COG-Setup-3.0.0-win-x64.exe` | A per-user installation, shortcuts, upgrades and an uninstaller |
| `COG-Portable-3.0.0-win-x64.zip` | An extracted application directory with the runtime included |
| `COG-Source-3.0.0.zip` | The complete tracked source, documentation and tests for this release |

**The Windows binaries are unsigned.** Compare downloads against `SHA256SUMS.txt`. COG includes its desktop runtime. Setting up additional tools requires publisher downloads. No Codex binaries, editor adapter, accounts or offline toolchain bundle are included in these downloads.

## What changed

- **Open Codex without waiting for unrelated checks.** A verified CLI can launch while browser, account, GitHub and development inventory checks finish independently. COG supports native releases and public npm launchers. It recognizes PowerShell package aliases and separates Edge, Chrome and Chromium.
- **Use the interface your CLI actually supports.** COG checks command help, refreshes capabilities after changes and offers supported launch, resume and fork options. Inspect the project, profile, terminal, access choices and exact command before authorizing a launch.
- **Set up a computer from the GUI.** Installation Center can reuse healthy software or install verified private versions. The complete setup includes Codex, the ACP adapter and necessary dependencies. For terminal-only use, choose **Install Codex CLI**.
- **Prepare a project.** Universal Development Center scans existing tools, reads project metadata, offers scoped profiles and runs controlled compilation or runtime checks. It shows which providers offer only discovery, which can run tests and which have managed installation routes.
- **Keep control of changes.** Updates check running processes. Review plans before repair, preview a restore, and keep the last working private version. Guardian is optional. Public reports omit personal paths.

## Moving from 2.0

Close the COG window and run Setup as the same Windows user. Back up the COG vault separately if you use it. Compatible preferences migrate in memory. An invalid Ungoogled Chromium selection is cleared. Previous encrypted backups remain available. No change to global Codex settings, authentication or system PATH is required for basic use.

## Verification and limits

The release matrix covers CLI 0.169.0, 0.177.4 and 0.178.0, a Windows v2 upgrade, the three Windows distributions, private package tests, ACP negotiation, local CLI session creation and controlled development workloads. Consult `VERIFICATION.md` and `PUBLICATION-VERIFICATION.json` for counts, evidence and limitations.

The first-start exercise used reduced Windows rights and isolated profiles on an existing computer. A pristine Windows installation and real account enrollment remain unverified. External installers, IDE end-to-end sessions, physical Android devices and Windows ARM64 are outside the verified release boundary. Support varies by tool and installed version.

[Installation](INSTALLATION.md) · [Compatibility](COMPATIBILITY.md) · [Development Center](UNIVERSAL-DEVELOPMENT-CENTER.md) · [Provider matrix](PROVIDERS.md) · [Recovery](RECOVERY.md) · [Troubleshooting](TROUBLESHOOTING.md) · [Security](SECURITY.md) · [Verification](VERIFICATION.md)
