# COG 3.0.0 engineering report

**Outcome** • COG remains an independent Windows application built around the official OpenAI Codex CLI. The launcher, installation lifecycle and development workflows share local services. Windows testing demonstrated real private setup and a Python project workflow on an existing computer. A complete new-computer journey including real account enrollment is **partially verified**.

[Verification evidence](VERIFICATION.md) · [Test coverage](TEST-RESULTS.md) · [CLI compatibility](COMPATIBILITY.md) · [Provider capabilities](PROVIDERS.md)

## Project and baseline

The original repository is [chatgptopenaiagi/COG](https://github.com/chatgptopenaiagi/COG). The development branch `adaptive-guardian-3` descends from [`9e471b8`](https://github.com/chatgptopenaiagi/COG/commit/9e471b86e2c4a03ab36af903e51d66ac63722f98), the commit behind `v2.0.0` and `v2-guardian`. The previous releases were [1.1.0](https://github.com/chatgptopenaiagi/COG/releases/tag/v1.1.0) and [2.0.0 beta](https://github.com/chatgptopenaiagi/COG/releases/tag/v2.0.0). The v3 settings schema, independent launch architecture and managed runtime lifecycle justify a major version.

The project retains C#, WPF, the separate core library, current-user DPAPI vault, per-user Inno Setup distribution, portable package and Git history. The v3 build adds a self-contained single EXE and separate package, workstation and publication checks. There is no Python wheel, Windows ARM64 distribution, Linux application, Android application distribution or offline dependency bundle.

## Reproducing the launch failure

The [v2 reproduction](../scripts/reproduce-v2.ps1) uses a separate COG profile, an empty Codex home and the inherited machine PATH without user additions. Two separate runs used a build from the recovered v2 source and the published [v2.0.0 installer](https://github.com/chatgptopenaiagi/COG/releases/tag/v2.0.0) under a separate validation identity. Its SHA-256 was `4cf83fd362cfecb942eb6f5bced4ca3e23875840b3969be13e6012428e65e946`. In both tests the v2 window completed discovery, left the PowerShell and Codex fields blank and displayed the original warning when Open was pressed.

> Wait for discovery or login to finish; required tools must be available.

The same installation could be found with the full interactive environment. The controlled reproduction establishes a sufficient cause. The exact environment inherited by the originally reported window was unavailable.

| Observation | Evidence in the original code | Repair and regression |
|---|---|---|
| Empty PowerShell field | [v2 shell discovery](https://github.com/chatgptopenaiagi/COG/blob/v2.0.0/src/COG.Core/Discovery.cs#L30-L44) searched selected roots and PATH, required at least 7.7 and missed the installed Store route under the reduced PATH. | Resolve package metadata, aliases, command discovery, known locations and verified selections. Recheck the real program. Identify Windows PowerShell separately. |
| Empty Codex field | [v2 startup](https://github.com/chatgptopenaiagi/COG/blob/v2.0.0/src/COG/MainWindow.xaml.cs#L51-L60) skipped the entire CLI search when the PowerShell file was missing. A nonempty stale selection could prevent adoption of a working candidate. | Search for Codex independently. Validate version and help on supported launcher types. Test the reduced PATH in both the installer and portable package. |
| Launch still blocked after checks | [v2 readiness](https://github.com/chatgptopenaiagi/COG/blob/v2.0.0/src/COG/MainWindow.xaml.cs#L62-L100) depended on both instruments and a shared refresh or login flag. Browser and authentication work extended the shared refresh interval. | Separate bounded states, early CLI adoption and a direct action-specific recheck. Verify both decline and approval in the live window. |
| Chrome shown under the wrong label | [v2 settings](https://github.com/chatgptopenaiagi/COG/blob/v2.0.0/src/COG/MainWindow.xaml#L21) used a fixed Ungoogled Chromium label. The [v2 product filter](https://github.com/chatgptopenaiagi/COG/blob/v2.0.0/src/COG.Core/Integrations.cs#L24-L34) already rejected Google Chrome. The source does not establish how the path was entered. | Identify the product, distinguish browser families, prefer Edge for device authorization and clear incompatible legacy confirmations. Verify the migration on a v2-generated profile. |

The browser was a separate presentation defect. The underlying launch failure could occur with a working browser. No assumption about a damaged account or a broken Codex installation was necessary.

## Installed CLI compatibility

The active npm installation remained at **0.177.4**. Separate official Windows x64 binaries for **0.178.0** and **0.169.0** ran beside it. The [version matrix](COMPATIBILITY.md) links the upstream releases, documentation, verified commands and limitations. The tested 0.177.4 and 0.178.0 top-level command and option names matched. COG still checks both help and subcommand behavior because a future release can change either independently.

COG used a fresh local Codex home and a loopback test response to exercise execution, saved sessions, resume and fork. Separate Windows checks opened real interactive terminals. The tests made no paid model requests. No active engineering session was selected as a test session.

## Installation and development results

**Installation Center** resolves dependency relationships, inspects ownership, presents an approval plan and records the result of each component. The verified private path uses an official native CLI, publisher Node distribution and a separate ACP package. A compatible CLI dependency can be reused. Otherwise the adapter can keep its own compatible version. The project's official CLI stays separately selected. See [installation](INSTALLATION.md).

**Universal Development Center** generalizes a reference registry and activation approach. It reads optional local metadata, validates actual installations and records its own measurements. It imposes no fixed tool or category count. The [provider table](PROVIDERS.md) separately identifies discovery, diagnostic commands, functional workloads, installation and repair. Controlled projects exercise Windows binaries, managed and interpreted runtimes, Android artifact construction and a GPU computation. A build result does not imply execution on a physical Android device.

**Preservation** was tested with isolated profiles, synthetic credentials, selected real packages and before-and-after checks of a defined set of protected inputs. External engineering activity on a shared workstation can change unrelated files and process lists. The [verification report](VERIFICATION.md) states the specific comparison window. The [original v2 comparison](https://github.com/chatgptopenaiagi/COG/blob/v2.0.0/docs/ENGINEERING-REPORT.md) remains part of that earlier release's evidence.

## What users still need to decide

- Authorize downloads, external installers, license agreements, account access and deliberate persistent configuration changes.
- Decide whether local project scripts, editor settings and external tools are trustworthy. Review execution paths before approving a program.
- Confirm a real sign-in, permission policy and editor connection for their own account. An ACP handshake establishes protocol compatibility only.
- Review incomplete prerequisites and target-specific limitations in the lab. Hardware, external installers, device access and third-party package availability vary.

The [build guide](BUILD.md) describes the release gate and separate download verification. The [recovery guide](RECOVERY.md) distinguishes reversible COG selections from actions taken by the official CLI or an external package manager.
