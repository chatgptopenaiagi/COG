# COG 3.0 compatibility

COG is an independent Windows companion. OpenAI publishes and operates the [official Codex CLI](https://github.com/openai/codex). COG discovers the selected installation, reads its local interfaces and asks before opening it. Upstream documentation and the installed commands can change independently.

## Tested boundary

**Windows 11 x64 only.** Both self-contained publishes target [`win-x64`](https://learn.microsoft.com/en-us/dotnet/core/rid-catalog). The [Inno Setup architecture check](https://jrsoftware.org/inno-setup/documentation/topic_archidentifiers.htm) can permit an x64 installer on ARM64 Windows with emulation. The [private package catalog](../src/COG.Core/Installation/ReleaseCatalog.cs) checks the host architecture and declines private package resolution on ARM64. No native ARM64 distribution or verified emulation support is offered.

On 16 December 2026 the [npm distribution](https://www.npmjs.com/package/@openai/codex) and [latest stable GitHub release](https://github.com/openai/codex/releases/tag/rust-v0.178.0) offered **0.178.0**. The development machine kept **0.177.4** as its active npm installation. The comparison used separate Windows x64 binaries from the official versioned npm platform packages. The [COG 2.0 report](https://github.com/chatgptopenaiagi/COG/blob/v2.0.0/docs/ENGINEERING-REPORT.md) records 0.169.0.

| Official CLI | Test installation | SHA-256 of extracted comparison executable | Bundled model entries |
|---|---|---|---:|
| [0.169.0](https://github.com/openai/codex/releases/tag/rust-v0.169.0) | Isolated native x64 | `ce1945eb440b5481ed1233ebaf32b7056ee7e4e452fa62ffe1cbfb26103cdee0` | 9 |
| [0.177.4](https://github.com/openai/codex/releases/tag/rust-v0.177.4) | Installed public npm launcher | Varies with wrapper and installation | 12 |
| [0.178.0](https://github.com/openai/codex/releases/tag/rust-v0.178.0) | Isolated native x64 | `6eec5fe53d543a96e588e4c21810824b31154770dea9dac1ad2c1d9c8a177c42` | 12 |

These fingerprints identify the tested executables locally. Each platform archive was verified against npm integrity metadata. A bundled model entry does not guarantee account access. Tests used empty Codex homes, local sessions, a synthetic loopback response and official CLI commands. They did not require a paid model or a new login. See [verification](VERIFICATION.md).

## Feature matrix

“All three” means 0.169.0, 0.177.4 and 0.178.0 only. A help check establishes command syntax. Execution and protocol checks are labeled separately.

| Feature | Official reference | Installed 0.177.4 | Compared versions | COG integration |
|---|---|---|---|---|
| Interactive session | [CLI](https://learn.chatgpt.com/docs/developer-commands?surface=cli) | Real console startup | Help on all three, interactive startup on 0.177.4 and 0.178.0 | Home, Launcher and Projects open an independent terminal after confirmation. |
| Noninteractive work | [Non-interactive mode](https://learn.chatgpt.com/docs/non-interactive-mode) | `exec` ran locally | All three | Compatibility checks and test harness. COG does not submit a task during setup. |
| Resume and fork | [CLI commands](https://learn.chatgpt.com/docs/developer-commands?surface=cli) | Picker, ID and `--last` advertised. Local exec round trips passed. | All three | Native commands, validated selectors and optional session inventory. Each subcommand has its own option set. |
| Model, reasoning and profiles | [Configuration](https://learn.chatgpt.com/docs/config-file/config-reference) | `--model`, `--profile` and bundled efforts | All three | Select a supported effort for the chosen model. COG uses the documented `model_reasoning_effort` override only when the legacy interface is supported. |
| Project and scrollback | [CLI options](https://learn.chatgpt.com/docs/developer-commands?surface=cli) | `--cd` and `--no-alt-screen` | All three | The working directory is also supplied to the Windows process. Terminal scrollback remains host-dependent. |
| Access and approvals | [Permissions](https://learn.chatgpt.com/docs/permissions) | Three sandbox choices, `on-request` and `never` | Help on all three. Actual disposable Windows write probe on 0.177.4 and 0.178.0. | Per-launch controls, visible effects and explicit confirmation. See [Windows access](WORKSPACE-PERMISSIONS.md). |
| Authentication | [Authentication](https://learn.chatgpt.com/docs/auth) | Login, status, device, key via stdin and logout | Help on all three | Codex performs authentication. Browser and device use different flows. The API key route requires a vault selection and approval. |
| Skills, plugins and MCP | [Skills](https://learn.chatgpt.com/docs/build-skills), [plugins](https://learn.chatgpt.com/docs/plugins), [MCP](https://learn.chatgpt.com/docs/extend/mcp?surface=cli) | Local skills and supported list operations | Plugin and MCP list help on all three | Reads skill directory names and reduces structured lists to names and state. No server starts or extension installations by COG. |
| Instructions and persistence | [AGENTS.md](https://learn.chatgpt.com/docs/agent-configuration/agents-md), [config file](https://learn.chatgpt.com/docs/config-file/config-reference) | Local prompt preview available | Help on all three. New-process guidance verified on 0.177.4. | Optional reviewed section with selective undo. Configuration recovery is separate. |
| Code review | [CLI commands](https://learn.chatgpt.com/docs/developer-commands?surface=cli) | `review` advertised | All three | Reported as a CLI capability. Use Codex for review. |
| App Server | [Tagged interface](https://github.com/openai/codex/blob/rust-v0.177.4/codex-rs/app-server/README.md) | Stdio, schema and `thread/list` exercised | All three | Verifies the request schema including scope and read-only filters. Retains metadata only. Use the native picker when unsupported. |
| Experimental features | [Features](https://learn.chatgpt.com/docs/features) | `features list` advertised | All three | Read-only inventory. COG does not enable experiments or assume undocumented switches. |
| Update | [Official implementation](https://github.com/openai/codex/blob/rust-v0.177.4/codex-rs/tui/src/update_action.rs) | npm installation identified | All three advertise `update` | The command depends on verified ownership. Windows npm, official standalone, private COG and WinGet have distinct paths. |
| Deprecations | [Changelog](https://learn.chatgpt.com/docs/changelog) | `--config` labeled deprecated | 0.177.4 and 0.178.0. Older help differs. | No generic configuration passthrough. If unverified, the dependent control becomes unavailable. |

## Adaptation on the next release

1. COG searches public launchers and installation metadata. It prefers a working configured selection, checks provenance and probes version and help. An app execution alias and the desktop client alone do not prove a usable CLI.
2. It inspects subcommand help independently, reads the bundled model list where offered and verifies the available App Server schema in a disposable location. The cache uses a Windows-protected file, the selected path, CLI version, help, a format revision, file metadata, small-file digests and relevant wrapper, manifest or Node identity. It expires after 12 hours. It is an optimization, separate from installation integrity checks.
3. A changed identity invalidates the cached result. Individual options disappear or become unavailable. Review the refreshed compatibility report before accepting a changed launch. An unknown version with valid launch help retains basic launch.
4. The Windows sandbox diagnostic and credential-store override require both the relevant help and a version within the reviewed legacy range. Reasoning also requires a reported model and effort. The newer CLI must describe the key if outside the reviewed range. There is no assumed `--reasoning` switch.
5. The official interactive picker remains the fallback for incomplete App Server support. The effective account, project policy, saved permissions and upstream services can affect a session independently of local help.

## Stable changes since COG 2.0

This is a compatibility-focused review of the [official release history](https://github.com/openai/codex/releases) and [npm version list](https://registry.npmjs.org/@openai%2Fcodex). Preview builds are excluded. The links provide the detailed upstream changes. Intermediate versions were researched without replacing the installed CLI.

| Release | Relevant changes or limits of the published notes |
|---|---|
| [0.169.1](https://github.com/openai/codex/releases/tag/rust-v0.169.1) | No detailed verified highlights were supplied. |
| [0.170.0](https://github.com/openai/codex/releases/tag/rust-v0.170.0) | Windows updates, session behavior, permissions and MCP fixes. |
| [0.171.0](https://github.com/openai/codex/releases/tag/rust-v0.171.0) | Remote exec, command center and model catalog changes. |
| [0.172.0](https://github.com/openai/codex/releases/tag/rust-v0.172.0) | Exec resume, permission handling and lazy MCP connections. |
| [0.173.0](https://github.com/openai/codex/releases/tag/rust-v0.173.0) | MCP and daemon changes and npm package size reductions. Avoid depending on the internal vendor layout. |
| [0.174.0](https://github.com/openai/codex/releases/tag/rust-v0.174.0) | Cloud and environment options, approvals and resumption changes. |
| [0.175.0](https://github.com/openai/codex/releases/tag/rust-v0.175.0) | Cloud moved to switches including `exec --cloud`. The older `cloud` and `apply` commands disappeared. Legacy configuration overrides were deprecated. |
| [0.176.0](https://github.com/openai/codex/releases/tag/rust-v0.176.0) · [0.176.1](https://github.com/openai/codex/releases/tag/rust-v0.176.1) | Human approvals, exec JSON, skills and archived conversations. Patch release reviewed separately. |
| [0.177.0](https://github.com/openai/codex/releases/tag/rust-v0.177.0) · [0.177.1](https://github.com/openai/codex/releases/tag/rust-v0.177.1) · [0.177.3](https://github.com/openai/codex/releases/tag/rust-v0.177.3) · [0.177.4](https://github.com/openai/codex/releases/tag/rust-v0.177.4) | Plugins, steering, permissions, model catalog and patch releases. |
| [0.178.0](https://github.com/openai/codex/releases/tag/rust-v0.178.0) | Persistent mode, Windows cloud access, richer exec events and preservation of workspace, permission and model choices during resume and fork. Top-level option and command names matched 0.177.4 in local testing. |

COG does not automatically invoke cloud, review, archived-chat management or unattended execution. Those commands remain in the official CLI. [Installation and adapter compatibility](INSTALLATION.md) describes the independent ACP checks.
