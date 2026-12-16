# Expert guide

Switch to **Expert** above the navigation. The same window retains your current project, progress, selected tools and evidence. Use **Settings → Review and save** to persist your preferences. Access choices that need a separate confirmation are one-time launch choices.

## Inspect the actual launcher

1. Open **Diagnostics**. Locate the selected CLI, version, discovery source and capability results. A visible file can still be ineligible for execution.
2. Open **Settings** to review the Codex home, executable, shell and browser. For a private installation or an alternate executable, use **Installation Center → Advanced configuration**. Review any unfamiliar program before authorizing a check.
3. Choose **Revalidate compatibility** after an external update. COG runs version and help checks, then tests individual interfaces. While additional checks are pending, supported basic launch is available.
4. Use **Cancel selected check** or **Retry selected check** to isolate a slow provider. Starting a new check supersedes an earlier attempt for the same instrument.

See [compatibility](COMPATIBILITY.md) for what was observed on the tested CLI versions.

## Launch choices

- **Automatic** uses the appropriate executable, shell or wrapper without requiring Windows Terminal. An npm installation still needs Node. A script needs a compatible interpreter.
- **PowerShell** requests the selected shell explicitly. **CommandPrompt** and **WindowsTerminal** are offered only for compatible launchers. Choose Automatic if Windows Terminal cannot represent the argument or folder safely.
- **Keep terminal scrollback** requests inline terminal operation when supported. Terminal buffer size remains a host setting.
- **Model**, **reasoning** and **profile** controls follow the verified CLI interface. A bundled model listing is local metadata. Your account, provider and policy determine actual availability. Leaving an option empty delegates it to Codex.
- The **Codex profile** names an existing CLI configuration. A **development profile** selects a set of tools and a process environment. A project can use both.
- **Preview exact command** shows a PowerShell reconstruction of the process launch. **Copy PowerShell command** copies the same preview. Review private paths before sharing it. Starting a copied command outside COG bypasses COG's final review and revalidation.
- Review [workspace access and approvals](WORKSPACE-PERMISSIONS.md) before changing sandbox, approval or backend settings. An option being available does not establish that the desired write will succeed.

COG opens independent sessions in visible terminals. If a reviewed tool changes, verify it again. The standard CLI remains separately selected when a project profile activates another CLI.

## Sessions and processes

**Sessions → Refresh inventory** requests a page of metadata through the selected CLI's supported app-server interface. Select an entry to inspect the available fields and use **Copy ID**, **Open project folder**, **Resume** or **Fork**. **Next page** continues the inventory. Clear the selection to use an official picker. **Resume latest** delegates the choice to Codex.

A session identifier is private. A process ID identifies a particular operating-system process. COG does not guess which process owns a conversation. A saved record can outlive a terminal, and the state returned by a new inventory connection can differ from another live client's state.

## Updates and adapters

**Updates → Check for official updates** compares the selected CLI with the official stable release and checks the installation channel. A supported updater can be previewed, copied and launched with approval while relevant files are idle. A global npm update can affect other applications. For a private version, use **Installation Center** to select, pin, ignore, repair or restore a release. The update dialog and [installation guide](INSTALLATION.md) explain the scope.

**Codex ACP** lists the separate editor adapter, its runtime and IDE candidates. Select a launcher or test the adapter. A successful protocol negotiation verifies that connection. Each editor has its own integration settings and still needs an end-to-end editor check. See [authentication](DEVICE-AUTH.md) before changing the account used by a project.

## Development and diagnostics

- **Development** covers hardware, inventory, static project analysis, profiles, activation, tests, reports and optional Codex instructions. Start with the [development guide](UNIVERSAL-DEVELOPMENT-CENTER.md) and [provider matrix](PROVIDERS.md).
- **Skills & MCP** offers local skill discovery and supported CLI listings for installed plugins, MCP servers and feature flags. Missing interfaces are disabled. Configure extensions through their supported tools.
- **GitHub** checks the active GitHub CLI account. Use **Connect GitHub** only if you intend to sign in. To verify repository visibility, enter `owner/repository` and select **Check repository**. This read operation does not test push permission.
- **Guardian** monitors the selected environment on request. **Diagnostics** shows individual state and sanitized event history. Local paths and account names can appear in the detailed views.
- **Recovery** handles COG preferences. The **Credential vault** has its own encrypted backup and restore controls. Installation receipts, IDE edits, PATH and development selections have distinct rollback actions. See the [recovery guide](RECOVERY.md).
