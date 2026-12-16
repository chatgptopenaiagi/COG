# COG 3.0 • Adaptive Guardian Engineering Edition

COG (Codex Guardian) is an **independent Windows 11 x64 application** for setting up development tools, checking projects and opening the [official OpenAI Codex CLI](https://github.com/openai/codex). OpenAI's CLI runs each coding session. COG is developed by independent contributors and has no affiliation with OpenAI.

[Download 3.0.0](https://github.com/chatgptopenaiagi/COG/releases/tag/v3.0.0) · [Installation](docs/INSTALLATION.md) · [Getting started](docs/BEGINNER-GUIDE.md) · [Compatibility](docs/COMPATIBILITY.md) · [Verification](docs/VERIFICATION.md)

![COG in Simple mode with a sample project, recent folders and independently checked local tools](docs/images/home.png)

## Choose one download

| Want to… | Download | What to do |
|---|---|---|
| Open COG immediately | [Self-contained EXE](https://github.com/chatgptopenaiagi/COG/releases/download/v3.0.0/COG-3.0.0-win-x64.exe) | Run the single file in a local folder. |
| Install shortcuts and an uninstaller | [Windows setup](https://github.com/chatgptopenaiagi/COG/releases/download/v3.0.0/COG-Setup-3.0.0-win-x64.exe) | Run Setup as your normal Windows user. |
| Keep the application files together | [Portable ZIP](https://github.com/chatgptopenaiagi/COG/releases/download/v3.0.0/COG-Portable-3.0.0-win-x64.zip) | Extract the whole ZIP, then open `COG.exe`. |

**Unsigned Windows binaries.** Check [SHA256SUMS.txt](https://github.com/chatgptopenaiagi/COG/releases/download/v3.0.0/SHA256SUMS.txt) before running them. The .NET desktop runtime is included. New tools require downloads from their publishers. COG does not bundle Codex, an account, credits or an offline programming environment.

## Open your first project

1. **Already have Codex?** Choose **Use existing installations**. If the CLI is missing, choose **Install Codex CLI** for the native program or **Install complete Codex environment** to include the ACP editor adapter and its required runtime. Review sizes and locations, then approve.
2. Open **Authentication** if you need to sign in. Use the official flow offered by your selected CLI. A sign-in check, missing browser or absent editor cannot hold up an otherwise valid local launch.
3. On **Home**, browse to a folder, choose **Open Codex CLI** and confirm the exact launch. Your terminal can stay open after COG closes.
4. To prepare another language, choose **Prepare my computer for programming**. Pick a goal, review what was found, choose any missing components and run the applicable checks.

![First start in a disposable Windows profile with no selected development tools](docs/images/first-start.png)

## What COG checks

- **Launcher and sessions.** COG probes the actual executable's version and help, adjusts options individually, and uses supported Codex commands for new sessions, resume and fork. It can read session metadata through the official app-server interface.
- **Installation Center.** Discovery, approval, verified downloads, private versions, updates, selective repair and recovery share a single installation inventory. An ACP handshake is tracked separately from sign-in and editor setup.
- **[Universal Development Center](docs/UNIVERSAL-DEVELOPMENT-CENTER.md).** Discover local installations, analyze project files, select tool versions per project, and compile small controlled programs. Check the [provider table](docs/PROVIDERS.md) for what each integration can actually do.
- **Expert mode.** Inspect command lines, provenance, dependencies, verification evidence and restoration previews. Guardian monitoring is optional. Public reports omit local identities. Private reports can expose paths and should stay on your machine.

![Development Center displays local evidence and a choice of programming goals](docs/images/development.png)

## Verification boundary

The [test report](docs/VERIFICATION.md) distinguishes installed and portable Windows tests, reduced-rights setup, real packages, isolated fixtures, local CLI sessions and physical hardware. The reference tests used an existing Windows workstation. A pristine Windows installation, real account enrollment and a complete programming workflow for every listed provider remain outside that evidence. Screenshots show COG running with example projects or disposable test profiles.

## Documentation

| Task | Read |
|---|---|
| Choose a launch mode or diagnose a disabled control | [Expert guide](docs/EXPERT-GUIDE.md) · [Workspace access](docs/WORKSPACE-PERMISSIONS.md) · [Troubleshooting](docs/TROUBLESHOOTING.md) |
| Sign in or protect local information | [Authentication](docs/DEVICE-AUTH.md) · [Security](docs/SECURITY.md) |
| Monitor or undo a change | [Guardian](docs/GUARDIAN-DECISIONS.md) · [Recovery](docs/RECOVERY.md) · [Configuration](docs/CONFIGURATION-FORENSICS.md) |
| Inspect the engineering work | [Engineering report](docs/ENGINEERING-REPORT.md) · [Architecture](docs/ARCHITECTURE.md) · [Build and test](docs/BUILD.md) |
| Review the release | [Changelog](CHANGELOG.md) · [Release notes](docs/RELEASE-NOTES.md) · [Third-party notices](docs/THIRD-PARTY-NOTICES.md) |

Previous releases and their original evidence remain available in [GitHub Releases](https://github.com/chatgptopenaiagi/COG/releases).


