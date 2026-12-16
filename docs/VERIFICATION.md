# Windows engineering verification • COG 3.0.0

**Release scope** • Independent Windows 11 x64 desktop companion. The release includes the self-contained EXE, installer and portable ZIP. The complete fresh-computer experience is **partially verified**.

| End-to-end question | Result |
|---|---|
| Can a user open one EXE, approve complete setup and get a working CLI and adapter? | **Demonstrated in isolation on Windows.** The GUI ran with reduced rights, a fresh COG profile, a separate empty Codex home, private tool selection and a system-directory-only process PATH. It used live publisher downloads. |
| Can that user select a programming goal and test it? | **Demonstrated for Python.** The app identified the interpreter and pip, planned a single private package, verified both and launched the real CLI with the project environment. |
| Was it a pristine Windows computer? | **No.** This was an existing Windows workstation. Software elsewhere on the computer remained installed. The test did not use a fresh VM or a different Windows account. |
| Did the test enroll an account and send a live model request? | **No.** It opened an official interactive welcome or sign-in screen. Existing sign-in status was checked separately. Device authorization and API-key delivery used synthetic inputs. Local CLI session tests used a loopback response. |
| Can COG automatically complete every programming goal on every machine? | **Unverified.** Installation, compilation, driver, license, editor and device support differ. The [provider table](PROVIDERS.md) distinguishes discovery, diagnostics, functional checks and repair. |

[Scenario coverage](TEST-RESULTS.md) · [Engineering findings](ENGINEERING-REPORT.md) · [Build instructions](BUILD.md) · [Source tests](https://github.com/chatgptopenaiagi/COG/tree/v3.0.0/tests)

## Test machine and protection

Windows 11 Pro Insider Preview, build 29716, x64. The reference environment included PowerShell 7.7.1, the public npm entry point for Codex CLI 0.177.4, Git 2.56.1, GitHub CLI 2.106.1, Node 26.14.0, npm 11.21.3, the .NET SDK 11.0.101 and Visual Studio 2026. COG can open without those development tools installed.

The public application was built with warnings treated as errors and includes .NET desktop runtime 10.0.16. The published Windows applications have no publisher signature. The installer used Inno Setup 7.1.1. The single EXE and the installed COG.exe both reported [PE machine type](https://learn.microsoft.com/en-us/windows/win32/debug/pe-format) 0x8664 (x64). The Setup launcher reported 0x014c (x86) and uses [64-bit installation mode](https://jrsoftware.org/inno-setup/documentation/topic_32vs64bitinstalls.htm) for the x64 application. All three Windows executables reported product version 3.0.0 and Windows signature status `NotSigned`.

## Evidence for this build

The build completed on 2026-12-16 UTC. The installer and portable ZIP carry the same 405 payload files. The [release verifier](../scripts/prepare-release.ps1) checked the build identity and evidence digests before counting these results.

| Passed suite | Assertions passed |
|---|---:|
| Distribution integrity, installation, upgrade and removal | 47 |
| WPF behavior using installed assemblies | 91 |
| Installed WPF first start with simulated HTTP failures | 13 |
| Core, terminal, permission and regression checks | 300 |
| Installer and development fixtures | 178 |
| Three live CLI versions | 50 |
| Official package catalog and integrity | 45 |
| Language distribution sources | 8 |
| External installer metadata and publisher checks | 8 |
| Real CLI, Node.js, npm and ACP lifecycle | 61 |
| Private shell, Git, GitHub CLI, CMake and Ninja | 43 |
| Private Java, Kotlin and Gradle | 28 |
| Private Android CLI and Dart | 20 |
| Private Rust with native compiler integration | 14 |
| Private Python, Go, SQLite and .NET SDK | 42 |
| Private Flutter and reverse dependency removal | 14 |
| Workstation discovery, Codex integration and workload assertions | 52 |

Each row counts assertions, including related assertions across the same workflows. The workload table below counts execution steps separately. Do not treat these counts as unique features, working installations on another computer or project readiness scores.

| Windows UI Automation | Checks passed | First window (ms) | CLI ready (ms) |
|---|---:|---:|---:|
| Installer | 31 | 3654 | 5343 |
| Portable ZIP | 31 | 3307 | 5155 |
| Self-contained EXE with live setup | 43 | 2328 | 166681 |

Times are single local observations measured by Windows UI Automation. First window means the automation could interact with a responsive top-level window. The single EXE's CLI time includes discovery, the approved live downloads, staging, validation and adapter checks. Timings will vary by computer and network.

### What the package checks established

- Setup installed under an isolated validation identity, created the expected shortcuts and ran the installed WPF assemblies. File hashes were checked before and after the tests. The registered uninstaller removed the validation application and its shortcuts.
- An independently downloaded v2.0.0 installer matched the known SHA-256. Its original library wrote synthetic settings, a DPAPI vault and an encrypted backup. The upgrade validated v3 files, migrated preferences without rewriting on first read, preserved the vault bytes and selectively restored a legacy preference.
- An independently extracted portable directory matched the same payload manifest. The installer and portable GUI checks resolved the user npm launcher and real PowerShell installation with the machine PATH, then reached consent. Both decline and actual approval were exercised. An isolated interactive CLI reached an official welcome screen and exited through normal keyboard input.
- The standalone EXE was the only application file in its launch directory. Three native WPF dependencies loaded from the bundle extraction area matched the directory distribution byte for byte. The Windows module list showed no mapped files under a shared .NET installation. Windows can still supply operating-system libraries. See [Microsoft's single-file deployment notes](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview) and [runtime explanation](https://devblogs.microsoft.com/dotnet/announcing-net-6/).
- The first-start UI showed changing download measurements, transfer speed and an enabled cancellation control. The plan required no user PATH edit. The private CLI ran without PowerShell 7 or a system Node.js selection.
- Authentication status for the existing home, the active GitHub CLI connection and read access to the original repository were confirmed separately through the packaged COG library. No real account login, logout or API-key submission was attempted.

## Official CLI and package evidence

| Official Codex CLI | Launch path | Live checks passed |
|---|---|---:|
| 0.169.0 | Separate native comparison package | 16 |
| 0.177.4 | Existing public npm launcher | 16 |
| 0.178.0 | Separate native comparison package | 18 |

The [CLI report](COMPATIBILITY.md) records help, command and configuration differences. Session tests exercised real exec, resume, fork, ID preservation and app-server listing with temporary homes. Local permission checks included an exact disposable write under the supported MXC backend on 0.177.4 and 0.178.0. Optional update checks identified the actual npm channel and found the stable release. Running sessions blocked update execution. No global CLI version changed.

### First start and tool versions

After approval in the single EXE, setup and the Python workflow verified 28 package files totaling 451,375,035 bytes. This is the size of the checked files. Protocol overhead and metadata requests are excluded.

| Component | Installed version | Operation time (s) | Result |
|---|---|---:|---|
| Codex CLI | 0.178.0 | 63.4 | Completed |
| Node.js | 26.15.0 | 20.45 | Completed |
| Codex ACP | 2.16.0 | 65.62 | Completed |
| Python | 3.15.3 | 41.82 | Completed |

The separate package tests used disposable profiles and rechecked publisher evidence for cached downloads. They exercised side-by-side installation, selection, restoration, refusal to remove a referenced package, repair of a damaged private package and removal of the test installations.

| Package group | Private versions tested | Selected evidence |
|---|---|---|
| CLI, Node.js and ACP | Codex native 0.178.0, Codex via npm 0.177.4, Node 26.15.0, bundled npm and npx 11.21.3, optional npm 12.2.3, Codex ACP 2.16.0 | Version and help, capability check, protocol initialization, explicit selection and rollback |
| Windows tools | PowerShell 7.7.1, MinGit 2.56.1.2, GitHub CLI 2.107.0, CMake 4.5.1, Ninja 1.13.2 | Publisher archive verification and runtime checks |
| JVM | Temurin 21.0.13.1+2, Kotlin 2.5.0, Gradle 9.9.4 | Separate private location, compiler and offline runtime tests |
| Mobile | Android CLI 1.1.17205650, Dart 3.14.4 | Android CLI diagnostic and Dart compile, target and execution checks. The existing Android SDK was unchanged. |
| Rust | Rust 1.100.1 | Offline Cargo and Rust execution with Windows artifact checks |
| Programming | Python 3.15.3, Go 1.27.5, SQLite 3.55.0, .NET SDK 10.0.405 | Local workloads, interpreter isolation, pip, project activation and file checks |
| Flutter | Flutter 3.50.3 | Private distribution with Git, activation, repeated planning and removal. Widget and desktop build coverage uses the workstation release below. |

The adapter and its compatible CLI dependency were tested independently of the standalone CLI. Successful ACP initialization and capability negotiation did not require a paid model or an authenticated editor. An explicitly selected newer CLI outside the adapter's declared dependency range remains experimental even if the handshake succeeds.

## Controlled functional workloads

The candidate's standard scan logged 436 observations in 16 categories across 208 locations in 2.59 seconds. This count includes different versions and incomplete tools. COG identified Java 17 and 21 separately, distinguished an incomplete NDK 28 from a usable NDK 30 and reported conflicting Android system image revisions without inventing a version. The lab kept a Windows graphics device reporting Code 43 separate from the NVIDIA computation result.

Two isolated instruction tests used a fresh official CLI process. It found exactly one COG section at each tested scope, first global and then project. Repeating the same integration left the file unchanged. Restoring the previous section preserved later edits. No real account instructions or projects were edited.

COG recorded **21 verified workloads and 130 successful steps** using the development installations already available to this computer. The lab records separate tool and target evidence. Two rows can use the same build tools, as in the paired CMake and Ninja checks. The SDK row reports tested APIs because the SDK directory itself has no single release number.

| Tool | Version | Level | Steps | Observed result | Targets |
|---|---|---|---:|---|---|
| Codex CLI | 0.177.4 | Execution | 2 | Version and interface | Local |
| Node.js | 26.14.0 | Runtime | 1 | Deterministic calculation | Local |
| Git | 2.56.1 | Execution | 2 | Create and check a disposable repository | Local |
| Python | 3.15.2 | Runtime | 1 | Interpreter and calculation | Local |
| MSVC | 19.52.37032.0 | Target | 8 | Compile C and C++, inspect and run both | Windows x64 |
| .NET SDK | 11.0.101 | Target | 6 | Offline restore, build, inspect and run | Windows x64 |
| Java | 17.0.20.1+1 | Runtime | 2 | Compile and run | JVM |
| Kotlin | 2.4.0 | Runtime | 2 | Compile and run | JVM |
| Gradle | 9.9.3 | Runtime | 2 | Run offline build and check output | JVM |
| Rust compiler | 1.100.1 | Target | 25 | Run on Windows, check Android libraries and symbols | Windows x64, arm64-v8a, armeabi-v7a, x86, x86_64 |
| Cargo | 1.100.1 | Target | 4 | Build offline, inspect and run | Windows x64 |
| CMake | 4.3.1-msvc1 | Target | 5 | Configure, build with Ninja, inspect and run | Windows x64 |
| Ninja | 1.13.2 | Target | 5 | Configure with CMake, build, inspect and run | Windows x64 |
| Go | 1.27.4 | Target | 4 | Build, inspect and run | Windows x64 |
| Dart | 3.14.2 | Target | 4 | Compile, inspect and run | Windows x64 |
| Flutter | 3.50.2 | Target | 5 | Offline widget test, desktop build and PE check | Flutter test engine, Windows x64 |
| Android NDK | 30.0.16248370 | Target | 20 | Build shared libraries, inspect ELF and exports | armeabi-v7a, arm64-v8a, riscv64, x86, x86_64 |
| Android SDK | Multiple packages | Target | 22 | DEX, manifest, alignment and APK signature | Android API 37, Android API 36 |
| NVIDIA CUDA | 13.5.37 | Target | 5 | Compile and verify a GPU calculation | Windows x64, NVIDIA sm_86 |
| SQLite | 3.53.2 | Execution | 1 | In-memory query | Local |
| GCC | 16.2.0 | Target | 4 | Compile C, inspect PE and run | Windows x64 |

**Evidence levels** • Execution confirms a diagnostic or local command. Runtime verifies a deterministic calculation or expected result. Target also inspects a produced artifact, such as a Windows PE, Android ELF or APK. An Android target check does not mean the program was executed on a phone.

### Protection and report checks

The comparison covered 73 preselected tool, configuration, registry, instruction and project files. All 73 matched their pre-build SHA-256 values after this candidate's suites. All four CLI processes present at the start of this candidate's run still had their original start times. These observations cover the release test interval. The workstation's inventory and active process list changed during earlier development as other work continued. No active user session was targeted for cleanup. The comparison excluded authentication files and active databases.

The [binary gate](BUILD.md) inspected the actual compressed COG entries and the directory payload. The COG core DLL matched byte for byte. The GUI assembly embeds license text directly in the single-file distribution. The other distributions supply the same text in license files.

A separate report test used a filtered local inventory. Poppler rendered the four-page A4 PDF, and text extraction found no tested private path or credential markers. A second PDF preserved a sample multilingual path. A separate PDF reader found no document metadata. A larger run exported 439 candidate records from a disposable scan into all six public formats. The PDF had 41 correctly numbered pages. The exported text, Markdown, HTML, JSON, CSV and extracted PDF text passed the same checks for private markers. The 439 records include alternatives, metadata and incomplete packages. Functional verification has its own counts above. These checks cover known test data and patterns. Inspect a report before sharing.

For a smaller developer check, a fresh process ran the [three-tool example](BUILD.md) and passed seven assertions for the inventory, Node.js, Git, Python, persistence and rescan. These development assertions are separate from the distribution counts.

Before publication, an additional local check confirmed that a desktop checkout in an Apache document root could serve its README. A [directory-only rule](SECURITY.md) changed the local result from HTTP 200 to 403. Requests for a nested guide and a build report returned 403 as well. This check covers the local Apache configuration used during testing.

## Limitations and corrections

| Earlier observation | Correction and retest |
|---|---|
| The original release finished discovery with empty fields on machine PATH. | Reproduced on both a recovered source build and the published v2 installer. The packaged v3 installation and portable copy located both tools and launched in the same class of environment. |
| A slow first probe timed out. A terminal inherited a noninteractive terminal setting. | Retry a timed-out version check once within a deadline and prepare only the interactive child's environment. Verified the CLI rendered its own welcome or sign-in UI. |
| An early validation run could open a live device page while displaying a synthetic code. | Kept the synthetic UI off-screen and disconnected its external browser action. Separately verified the planned browser and destination. The test did not submit credentials. |
| An npm install rejected incomplete platform metadata. An early private Python package lacked pip and a check left bytecode files behind. | Retained dependency metadata for other platforms in the verified lock, provisioned pip from the offline wheel and isolated generated caches. Rechecked private package fingerprints. |
| A Google SDK launcher could download a second program during an isolated check. A JVM failed to resolve libraries under some Unicode paths. | Exclude the downloader from active discovery. Validate the full Android CLI before use. Verify Java and Kotlin in a separately selected compatible location. The [installation guide](INSTALLATION.md) describes the remaining path restrictions. |
| The v2 upgrade left an obsolete runtime diagnostic file. An early automated launch run timed out at confirmation. | Retire the known previous file only on an exact match. Identify the launch prompt by process, project and text, decline unexpected prompts and retest normal uninstallation. |
| The private Flutter cleanup tried to remove Git first. | The installer correctly refused to remove the active dependency. The test now verifies this refusal and then removes packages in reverse dependency order. |
| A live app-server test could time out after an otherwise successful role check. | A separate experiment showed a process could exit while inherited pipes remained open. The test now requires successful process exit and bounds its private streams independently. Three fresh development runs passed 50 checks each, followed by the packaged run. |
| A directory publish reused a test build that recorded the private source folder in its PE debug directory. | Withheld that candidate. Compiled both distributions in fresh output trees and added a build check for debug records, local path markers and exact core DLL equality. The check rejected the earlier DLL and a known marker. |
| A documentation check found that the SQL command client link led to a missing page. | Both the application and its generated provider table now use the [specific Microsoft utility guide](https://learn.microsoft.com/en-us/sql/tools/sqlcmd/sqlcmd-utility). |

No fresh Windows VM, actual new account enrollment, paid model call, live IDE conversation, cross-account vault migration, physical printer, physical Android deployment, ARM64 execution or fully offline toolchain bundle was validated. WinGet machine changes, Visual Studio installation or modification, Android SDK changes, Rustup repairs and permanent user PATH registration were not applied to the shared workstation. Their metadata, plan or isolated change tests establish a narrower result.

## How to verify a download

The [release page](https://github.com/chatgptopenaiagi/COG/releases/tag/v3.0.0) includes `SHA256SUMS.txt` and `PUBLICATION-VERIFICATION.json`. The JSON records the local prepublication gate, commit and build identity. Check the digest for your chosen download against the corresponding line in the manifest. The [release verifier](../scripts/verify-release.ps1) independently checks the exact set, tag, digest and downloaded contents at the draft and public stages. Local test data, profiles and workspaces are excluded from release attachments.
