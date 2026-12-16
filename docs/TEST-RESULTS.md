# Test coverage and scenario boundaries

The [verification record](VERIFICATION.md) contains the numbered release results. This page maps them to user scenarios. A fixture result covers only the condition stated in its row. Tests do not remove system tools to simulate a new computer.

## First start, install and recovery

| # | Condition | Test method and coverage |
|---|---|---|
| 1 | Fresh Windows | **Unverified on a pristine OS.** The single EXE ran on an existing Windows 11 desktop under a restricted token in a new directory, with a new profile and system-directory-only process PATH. |
| 2 | No Codex | Private-only setup found no selected CLI, installed a real native release and launched its interactive welcome screen. |
| 3 | No ACP | The same approved plan installed the adapter and tested the protocol without signing in. |
| 4 | No Node or npm | First-start setup resolved a private Node archive including npm and npx. The native CLI is an independent component. |
| 5 | No PowerShell 7 | Private-only setup proceeded without selecting PowerShell 7. Windows built-in facilities remained present. |
| 6 | No Git | The complete Codex graph did not require Git. The separate Flutter graph orders Git before the SDK. |
| 7 | No WinGet | The private graph ran without a selected package manager. External package-manager features require their respective managers. |
| 8 | No shared tool registry | A clean home and local inventory passed discovery and setup. Missing and malformed external metadata were covered separately. |
| 9 | Existing working CLI | Installed and portable window tests used the existing public npm launcher. The private installer repeated an already satisfied plan with zero changes. |
| 10 | Older CLI | A version fixture produced a reviewed update plan. Live tests compared separately installed releases and checked the upstream stable feed. |
| 11 | Multiple CLIs | Tested private native and npm versions side by side, a project-bound CLI and a separate ACP dependency. |
| 12 | Broken npm wrapper | A controlled failing wrapper was rejected. Unrecognized or modified wrappers did not inherit execution approval. |
| 13 | Missing private executable | A disposable private tool was made incomplete. Discovery detected it and repair restored only that tool. |
| 14 | Damaged archive | Injected invalid lengths, checksums, links, unsafe names, unexpected hosts and expansion failures. Invalid packages never became active. |
| 15 | Interrupted download | Controlled HTTP responses exercised partial content, restart on ignored ranges, cache revalidation and cancellation. |
| 16 | Insufficient space | A controlled budget check refused the plan. No live drive was filled to force an error. |
| 17 | Offline | The installed WPF window handled simulated publisher failures, bounded retries separately for both CLI metadata sources and kept project selection, Settings, Recovery and Diagnostics available. Existing launch remained independent. |
| 18 | Proxy failure | An in-process HTTP 407 response produced proxy-specific advice without displaying the response body. The WPF fixture left no pending approval or installed package. A managed enterprise proxy was unavailable for a live test. |
| 19 | Incompatible ACP dependency | Version constraints, pins, changed overrides and missing Node were tested. A real repair retained the standalone CLI and reused a compatible dependency. |
| 20 | Active sessions | An existing CLI blocked the external update action. An isolated running interpreter blocked removal of its active script. Existing PIDs and start times were compared. |
| 21 | Unicode directories | Used non-ASCII project and profile paths. Some publisher Java tools need an alternate compatible runtime directory. |
| 22 | Spaces and punctuation | Exercised shell quoting, preview, child environment, argument boundaries, working directory and exit codes. Unsafe host-specific inputs were rejected. |
| 23 | Standard user | Ran first start and a real private installation with reduced Windows rights. The Windows identity was the same. A separate freshly created account was not tested for 3.0. |
| 24 | Failure followed by recovery | Exercised interrupted journals, failed post-save checks, restoration before removal commit, completion after commit and refusal to discard changed files. |
| 25 | Repeat install | The real core package graph generated no changes on a second pass. Instruction and editor integrations also checked idempotence. |
| 26 | Upgrade from v2 | Ran the actual prior installer, created a synthetic v2 profile, upgraded in the same disposable installation and checked migrated settings, protected vault, restore and uninstall. |
| 27 | Existing signed-in profile | Checked the live account through the CLI status operation. Synthetic sign-in flows covered already-authorized, change, error, expiry, retry and cancellation. No real account change was attempted. |
| 28 | Missing or damaged configuration | Tested first-run defaults, invalid preferences, backups, unreadable installation state and selective development inventory recovery. |
| 29 | Cancellation | Tested a cancelled first-start metadata request while the WPF dispatcher was active, individual discovery cancellation, transport cancellation, inventory protection, cancellation before verification and cancellation during device sign-in. External installers retain their own controls. |
| 30 | Restore previous version | Activated and verified a retained private CLI and adapter, with dependency checks. Reverted the runtime selection without replacing an external installation. |

## Development regressions

| Scenario | Expected distinction | Evidence and limit |
|---|---|---|
| Incomplete NDK | Missing files in one family do not disqualify another. | Compared an incomplete 28.x package with 30.x metadata. Compiled and inspected native libraries with the working NDK. No shared NDK repair was run. |
| Android system image | Two conflicting metadata revisions should both remain visible. | Compared source revision 7 with registration revision 8. No trusted revision was inferred. The system image was left alone. |
| Project CMake 3.22.1 | A newer desktop CMake cannot automatically satisfy an exact Android requirement. | Static metadata and version-resolution tests. The pinned SDK component was not installed on the reference machine. |
| Multiple Java runtimes | Keep explicit versions and IDE-bundled Java distinct. | Tested version selection, conflicting constraints, child activation, a private JDK and controlled builds. |
| GPU Code 43 | A device-specific issue and another GPU's working computation can coexist. | Checked Windows device state and a separate NVIDIA CUDA workload. No driver change. |
| Rustup proxies | A supported proxy and its active compiler have different roles. | Checked link identity, toolchain activation, Cargo, host compilation and installed Android targets. |
| Duplicate interpreters and database clients | PATH order and project activation can differ. | Tested distinct paths, shadowing, selected versions and isolated Python and SQLite execution. |

## Additional boundaries

- **Session management** used real official executables with an isolated home and local loopback response. A fork kept the original ID intact and received its own ID. Interactive picker arguments were accepted by the CLI. A real user conversation never served as a fixture.
- **Reports** include fixture checks for private-data exclusion across formats. PDF output also received a visual and text extraction check. Physical printing was not tested.
- **IDE integration** used disposable configuration files with JSON comments, byte-order marks, simultaneous edits and selective restoration. A successful adapter handshake cannot attest to a live IDE session.
- **External software** was checked through supplier metadata, installer identity and plan validation where possible. No global installation, emergency process termination, account logout, permanent user PATH mutation, physical device deployment or shared development environment repair was required.

[Current verification record](VERIFICATION.md) · [Test sources](../tests) · [Historical v2 results](https://github.com/chatgptopenaiagi/COG/blob/v2.0.0/docs/TEST-RESULTS.md)
