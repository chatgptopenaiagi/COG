# Installing COG 3.0 and your development tools

## 1. Download one file

Open the [3.0.0 release](https://github.com/chatgptopenaiagi/COG/releases/tag/v3.0.0) on **Windows 11 x64**. Pick one of these ways to open COG.

| File | How it works |
|---|---|
| `COG-3.0.0-win-x64.exe` | Run the application directly. The single file includes the desktop runtime and extracts required native libraries under your Windows account. |
| `COG-Setup-3.0.0-win-x64.exe` | Run the per-user installer. By default it installs into `%LOCALAPPDATA%\Programs\COG`, creates desktop and Start shortcuts, and registers an uninstaller. |
| `COG-Portable-3.0.0-win-x64.zip` | Right-click, choose **Extract All**, and open `COG.exe`. Keep the other files beside it. |

All three contain the same application functionality. Portable describes the application files. COG's per-user data stays on the computer and encrypted data remains tied to that Windows account. You do not need a developer SDK, Git, WinGet, Node.js, npm, PowerShell 7 or Codex to open COG.

**These binaries are unsigned.** Use the exact repository and release above. Compare a trusted file-hash viewer's SHA-256 for the file with its entry in `SHA256SUMS.txt`. A hash can detect a damaged download. It cannot independently establish publisher identity if both the file and manifest have been replaced. Respect Windows security policies. Do not disable antivirus, change execution policy or bypass a blocked download.

COG can open offline. Installing additional tools normally needs the internet, including access to publisher version metadata even when an archive is cached. There is no bundled offline Codex environment. Check the [verification boundary](VERIFICATION.md) for what has been tested.

## 2. Choose how much to set up

The first window checks the local computer. Give discovery a moment to find any existing installation. You can always return to **Installation Center**.

| If you want… | Choose… |
|---|---|
| To continue using the tools you own | **Use existing installations**. Review any unrecognized executable in **Manage installation locations**. |
| The official CLI for a terminal | **Install Codex CLI**. The private native distribution works independently of Node, the editor adapter and a separate terminal host. |
| The CLI and the editor adapter | **Install complete Codex environment**. The plan includes compatible prerequisites only where needed. |
| A particular programming language | **Prepare my computer for programming**. Pick a goal in [Development](UNIVERSAL-DEVELOPMENT-CENTER.md). |
| Individual components or an alternate source | **Custom installation**. Select the desired items, review version choices, then **Install selected**. |
| To inspect, troubleshoot or work offline | **Continue without installing**. Installation and recovery stay accessible. |

![Installation Center on a running Windows test build](images/installation.png)

COG checks release metadata, dependencies, selected versions, existing ownership, download size and local space. Unknown sizes and estimates are labeled. For ZIP packages it checks uncompressed sizes before extraction. Keep extra room for staging and any prior versions you want to retain.

**Review the plan**. Look for each item being kept, installed or handed to an external installer. Choose **Approve and install** only if it matches your intent. COG verifies packages before using them and validates programs before selecting them. Windows, publisher installers and license prompts can still require your attention. With a multi-component plan, completed components can be kept if a later one fails. See [Recovery](RECOVERY.md).

## 3. Verify and sign in

Choose **Verify installation**. A Windows file on its own does not pass a runtime check. The Codex check requires working version and help commands. The ACP test requests protocol initialization in a disposable profile.

Open **Authentication** and **Verify status**. If your account is already signed in, keep it. Otherwise choose a supported method in the [authentication guide](DEVICE-AUTH.md). You do not need an account to run a local installation test. COG does not buy subscriptions, create API keys or ask a model to test your installation.

On **Home**, use **Browse** to choose a project directory. Click **Open Codex CLI**, review the working directory, access and generated command, then authorize the launch. The terminal runs the real CLI. You can close COG without closing the terminal.

## Sources and ownership

- The preferred [native Codex distribution](https://github.com/openai/codex) comes from OpenAI's release metadata. Supported older native releases depend on the publisher continuing to expose a verifiable package for your architecture.
- **Codex via npm** installs [`@openai/codex`](https://www.npmjs.com/package/@openai/codex) in a private version directory using compatible Node.js and npm. COG also recognizes existing global npm installations and keeps them separate. See [Codex package metadata](https://registry.npmjs.org/@openai%2Fcodex) for the publisher's versions and integrity records.
- The [Codex ACP adapter](https://github.com/agentclientprotocol/codex-acp) is independently published as [`@agentclientprotocol/codex-acp`](https://www.npmjs.com/package/@agentclientprotocol/codex-acp). This release supports persistent private npm installation. See [adapter package metadata](https://registry.npmjs.org/@agentclientprotocol%2Fcodex-acp) for versions and dependencies. No separate verified Windows standalone adapter asset was available in the version reviewed.
- COG-managed packages go under `%LOCALAPPDATA%\COG\runtimes` by default. **Manage installation locations** lets you select a local folder for **new** versions. COG uses a `COG-runtimes` subdirectory. Existing installations remain in their original locations. Use a short writable folder without links or semicolons. Some JDKs and publisher batch files need simple ASCII paths.
- COG distinguishes private versions, system, user, project and package-manager installations. A private installation can sit alongside an externally managed one. Check what is active before changing a version.
- [WinGet](https://learn.microsoft.com/en-us/windows/package-manager/winget/) is an optional channel for mapped packages. Availability, architecture, prompts and versions can differ from the publisher's main feed. Visual Studio Installer, Android SDK packages and Rustup components have their own ownership and license rules. COG cannot undo their machine-wide changes.
- COG normally passes explicit paths or a private environment to a child process. **Add to user PATH** is optional. Review conflicts and use **Undo PATH entry** to remove a COG registration. Other applications may need a fresh process to see changes. No restart is required for the private setup.

## Configure an editor only if you use one

1. Open **Codex ACP**. Select **Adapter installation default** for normal use. For the tested 2.16.0 adapter, the package declares a Codex dependency in the `^0.177.4` range. The locked version was 0.177.4. COG can share a compatible executable or CMD launcher using process-scoped `CODEX_PATH`. Otherwise it keeps the adapter's own dependency separate. The default CLI selection never changes merely because an adapter is installed.
2. Select **Test ACP connection**. An explicit override is checked separately. A successful [initialization](https://agentclientprotocol.com/protocol/initialization) reports the negotiated protocol and capabilities. An override outside the adapter's declared range is experimental. The test process closes after initialization.
3. For supported [Zed](https://zed.dev/docs/ai/external-agents) or [JetBrains](https://www.jetbrains.com/help/ai-assistant/acp.html) configurations, close the IDE. Select **Configure integration**, review the exact entry and approve. Use **Open development environment** to check the client itself. **Restore previous configuration** removes only an unchanged COG entry. Android Studio detection is informational.
4. Recheck editor paths after changing private versions. A configured IDE can continue to point to a prior version. Keep it until the replacement entry works. Editor sign-in and a live conversation are separate tests.

## Updates and removal

**Updates** checks the selected official CLI installation. **Installation Center** manages individual components, versions, pins, ignored releases, optional notifications and managed updates. Stable releases are the default. Check for active sessions first. COG defers unsafe changes and never closes a working Codex session to apply an update.

To upgrade COG 2.0, close its window and run Setup under the same Windows account. Keep a vault backup separately. COG reads compatible settings and preserves legacy backups. See [Recovery](RECOVERY.md) for selective restore and uninstallation. For startup, network or verification errors, use [Troubleshooting](TROUBLESHOOTING.md).
