# Universal Development Center

Open **Development** from the navigation bar. The center answers three questions. What can this computer use now? What does my project need? Which tasks have actually worked here?

![Development overview in a Windows test profile](images/development.png)

## Start with a goal

1. On **Overview**, select what you want to make. **Prepare my computer** uses the current goal. **Prepare for AI** selects the Codex and adapter workflow.
2. Select **Check my computer**. A scan adds local evidence. The readiness display counts required items separately from optional ones. **Ready to test** means the required tools were located. **Checks passed** requires the applicable checks on the resolved versions.
3. Review any missing, incompatible or incomplete tool. **Fix detected problems** opens a plan. The [Installation Center](INSTALLATION.md) shows the required downloads, what it intends to keep or change and where. You can dismiss a plan without installing.
4. Choose **Test compilation** for the selected goal. Read the actual command results and any external limitations. A missing compiler, unavailable device or missing SDK does not prevent you from opening the native Codex CLI.
5. Choose an existing project or create a folder, activate the profile and review your launch. Creating a folder does not generate application code.

![A controlled Python verification in a reduced-rights test profile](images/python-results.png)

Examples include Codex Basic, AI-assisted development, Windows software, C and C++, Python applications, scientific Python, .NET, Android, Flutter, Rust, Java and Kotlin, websites, CUDA, databases, multiplatform software, games, automation and Go. A goal describes requirements. Availability of a private installer and the depth of functional testing vary by tool. See the [provider matrix](PROVIDERS.md).

## Find existing tools

| Scan | Scope |
|---|---|
| Quick | COG versions, selected CLI, environment locations and relevant project entries. Useful after changing a selection. |
| Standard | Adds the local registries, installed applications, Windows Store metadata, known locations, SDKs and toolchain details. Start here for a new computer. |
| Advanced | Extends the standard search within selected common program directories. Traversal has a depth and item budget. |
| Custom directory | Point at a local tool folder and set a depth. Use this for portable or nonstandard trees. The maximum depth is 12. |

Scans skip unsafe links, drive roots in custom mode and inaccessible locations. If a scan reaches a limit, narrow the folder. COG recognizes file metadata and package relationships before attempting execution. It can use fixed system queries and verified inventory utilities. A filename match or a record imported from a file does not grant permission to execute a program. Review a new file's provenance before approving it.

In **Tools**, filter the inventory and inspect a row for version, location, architecture, acquisition method, ownership, activation, evidence and known limits. The same tool can appear several times. **Shadowed** means another installation is found earlier during ordinary command resolution. A program outside PATH can still work by explicit activation. An unset optional variable alone is harmless.

The optional local `instruments/universal-development-infrastructure.json` and `instruments/android-sdk.json` under the effective Codex home are input sources. COG does not need them, overwrite them or upload them. The program can also recognize local web-stack tools. Its own versioned inventory stays under `%LOCALAPPDATA%\COG\development`. The protected state stores choices, history and verification evidence. A separate local `instruments.json` projection contains paths and fingerprints for reuse. Treat it as private. It is not a public report.

## Project analysis and activation

Choose **Project → Choose folder → Analyze project**. COG reads selected, size-bounded metadata for Python and Conda, npm, Rust, CMake, Gradle and Android, Flutter, Maven, .NET, Go and containers. It looks for declared requirements, versions and conflicts. The analyzer does not run project scripts, evaluate arbitrary Gradle or MSBuild code, install project packages or rewrite build files. Dynamic settings, parent builds, target-specific requirements and indirect dependencies may need review.

- A project needing Java 17 can have a different selection from an IDE using Java 21. Choose a matching distribution and use **Activate for this project**.
- A project pinning Android CMake 3.22.1 needs that Android package. A newer desktop CMake elsewhere does not satisfy the exact Android requirement. An incomplete NDK is kept separate from healthy side-by-side versions.
- Distinct C and C++ front ends, Rustup proxies, compiler binaries, virtual environments, Conda interpreters and ACP-owned dependencies retain their individual identities.

Use **Resolve project requirements** to inspect what can be selected or installed. **Test activation** checks command resolution in a fresh child process. **Open terminal** and **Open Codex with these tools** pass a scoped environment. It can include compiler paths and developer settings, Java, Python or Conda locations, Rustup and Cargo roots, Android SDK/NDK paths and portable runtimes. COG does not execute arbitrary activation hooks from an imported profile. Verify any project-controlled wrapper before using it. These choices do not rewrite Windows PATH or another terminal.

**Activate** applies to the COG session. **Activate for this project** or **Make default in COG** remembers a choice. To go back, clear the matching session, project or default selection, or choose **Restore previous configuration**. Review the command again when an executable or its verified identity changes.

## Reusable profiles

Under **Profiles**, clone a built-in profile or create one. Add required or optional tools, version constraints and, where useful, a preferred terminal, scrollback option, local project and verification policy. **Verify profile** tests the current resolution. **Activate profile** selects it for this session. **Use for this project** persists a folder-specific choice. **Open Codex with profile** still requires launch approval.

Portable profile export contains typed requirements, variants and preferences. Local project paths, the custom label, executable locations, credentials, command text and historical proof stay behind. Import resolves requirements against this computer. Verify the resulting choices here. **Export selected records** in recovery is different and deliberately includes local locations.

## Test lab

![Test lab with selectable workloads and a separate Rust Android option](images/laboratory.png)

You can test the current goal, selected tools, project requirements or the supported workloads. Start with **Verify my development environment** for diagnostics. **Test compilation capabilities** adds controlled functional checks. Allow time for compilers and use **Cancel** when necessary.

| Level | Evidence |
|---|---|
| 1 · Discovery | A local candidate was located. |
| 2 · Identification | The identity and available version metadata were checked. |
| 3 · Execution | A supported diagnostic or protocol exchange succeeded. |
| 4 · Compilation | A controlled build produced an artifact. |
| 5 · Runtime | An expected computation or program result was observed. |
| 6 · Target | Artifact structure, architecture, signatures or other applicable target properties were checked. Cross-compiles can reach this level without running on a device. |
| 7 · Real device | Reserved for actual execution on a compatible physical device. COG 3.0 does not certify physical Android devices. |

Levels apply to individual tests. Python calculations and ACP initialization have different evidence from native builds. A diagnostic alone cannot satisfy a provider's functional workload. Open **Command history** for recorded, filtered output, exit codes, expected results and durations. Replacing a tool or a recorded dependency can invalidate earlier evidence.

| Workload | What the check establishes |
|---|---|
| C, C++, CMake, Ninja, .NET, Rust, Cargo, Go, Dart | Controlled builds, expected results and applicable Windows target checks. Rust and Cargo need a working Windows linker. |
| Python, Java, Kotlin, Gradle | Interpreter calculation, JVM compiler/runtime checks or a local offline build. |
| Flutter | A controlled widget test and supported Windows build using available SDK caches. |
| Android SDK | Construction of a disposable test APK, manifest, DEX, alignment and signature checks with test-only signing material. |
| NDK and optional Rust Android | Builds shared libraries for detected targets. Inspects ELF class, architecture and exported symbol. The additional Rust option uses already installed targets. |
| CUDA | A compiler check and small GPU calculation where available. Hardware presence, driver response and kernel results are separate observations. |
| Git, SQLite, Node, Codex and ACP | Local test repository, in-memory SQL, deterministic JavaScript, CLI checks or protocol initialization. No production database operation, account enrollment or model call is needed. |

Artifacts are created in temporary work folders. Some publisher tools require cached components or update their own caches. Offline checks cannot supply absent toolchains. COG does not install drivers, enable virtualization or change firmware. **Read hardware** reports available processor, memory, graphics, device status, virtualization and storage information. Unavailable measurements stay unknown.

## Repair without replacing working tools

**Repair** or **Fix detected problems** first analyzes ownership. A private repair stages a replacement or supplies a missing dependency. External package changes are separate, explicit operations. Review license prompts and back up existing installations where appropriate.

- A compatible Rustup toolchain may offer missing Rustfmt or Clippy components. A private Rust archive supplies its own components. These are separate ownership models.
- Android SDK packages require an identified SDK root and a compatible package tool. Review the stable catalog and exact package names before accepting. A project-supplied path alone cannot authorize an SDK write. Conflicting package revisions require inspection.
- Where no provider can perform a supported repair, use the tool's publisher and rescan. Do not remove a working side-by-side version to silence a warning.

See [Recovery](RECOVERY.md) for interrupted installations, stale locations and backups. See the [verification report](VERIFICATION.md) for the actual test boundary of external installers.

## Optional guidance for future Codex sessions

Use **Codex** within Development. Choose the current project or Codex home and the tools to mention. Review the activation and diagnostic options. **Preview instructions** shows the proposed `AGENTS.md` section. Inspect it before **Apply reviewed section**. Existing instructions are kept. COG records the prior managed section, rejects ambiguous markers or conflicting edits and skips identical writes.

**Test with a fresh CLI** uses a supported local diagnostic to check discovery of the section. It does not prove what a model will do. File precedence and instruction limits can affect visibility. See [OpenAI's AGENTS.md guide](https://learn.chatgpt.com/docs/agent-configuration/agents-md). **Restore previous section** affects the unchanged COG section only. If your project is shared, review its diff before committing instructions.

## Reports and privacy

Open **Reports & recovery**. Choose **Public shareable report** for a filtered, allowlisted summary. Choose **Private engineering report** only for local use when you need paths. Filter the inventory, save as PDF, HTML, Markdown, JSON, CSV or text, or use **Print**. Inspect the result before sharing. Printing sends the selected report to the printer you choose. Never post a private inventory, test profile, backup or editor settings file as a bug report.

The **Provider capability matrix** describes what the software implements. Your own report describes what this computer has demonstrated. Counts are calculated locally and will change as you install, select and verify tools.
