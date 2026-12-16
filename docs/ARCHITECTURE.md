# COG 3 architecture

COG is a Windows desktop client. The official Codex executable owns conversations, authentication, policy enforcement and coding. The desktop app can start without any of the programs it manages. It installs no service, uploads no registry and needs no model for normal local discovery.

## Application boundaries

| Area | Entry points | Responsibility |
|---|---|---|
| Desktop | [MainWindow](../src/COG/MainWindow.xaml), [styles](../src/COG/Styles.xaml), [startup](../src/COG/App.xaml.cs) | WPF views and keyboard navigation. One instance per Windows user and COG profile. Simple and Expert views share selections and results. |
| Discovery | [Discovery](../src/COG.Core/Discovery.cs), [LauncherIdentity](../src/COG.Core/LauncherIdentity.cs), [Readiness](../src/COG.Core/Readiness.cs) | Locate candidates, distinguish public launchers and aliases, check provenance, and bound each operation independently. |
| CLI | [Capabilities](../src/COG.Core/Capabilities.cs), [LaunchPlan](../src/COG.Core/LaunchPlan.cs), [Processes](../src/COG.Core/Processes.cs), [Sessions](../src/COG.Core/Sessions.cs) | Derive controls from observed help, prepare the process, and use documented session interfaces. |
| Installation | [Installation Center](../src/COG/InstallationCenter.xaml), [core services](../src/COG.Core/Installation) | Plan dependencies, fetch verified packages, validate isolated runtimes and switch private versions. The ACP view shares the same receipts. |
| Development | [Development Center](../src/COG/DevelopmentCenter.xaml), [core services](../src/COG.Core/Development) | Discover and register existing software, resolve project requirements, activate process environments and record workload evidence. |
| Reliability | [Guardian](../src/COG.Core/Guardian.cs), [telemetry](../src/COG.Core/Telemetry.cs), [recovery](../src/COG.Core/Recovery.cs) | Interpret individual findings, preserve the current configuration and verify selected changes. |

The WPF partial classes handle navigation, consent and feedback. The core library provides the service implementations used by both the GUI and the command-line test harnesses. The [build](BUILD.md) creates a self-contained win-x64 directory for Setup and the portable archive, plus a separate single-file publish.

## Startup and launch

1. Read COG's settings, resolve the selected Codex home, and display the window. An unreadable profile exposes recovery. A new profile opens setup.
2. Start independent tasks for the CLI, shell, terminal, browser, home and optional utilities. The first valid CLI can populate the launcher while other providers are still running. A refresh supersedes the earlier attempt for the same instrument. Late results cannot replace a newer result.
3. Validate version and usage. Populate basic launch controls, then inspect subcommand help and supported structured interfaces. A missing flag removes its own control. The local capability cache has a freshness limit and includes path, version, help and relevant launcher or package identity.
4. Recheck the selected executable before an operation. Unfamiliar executables require a human review tied to a digest. A changed approval cannot silently authorize a replacement. A project may bind its own CLI, shell and Node runtime through verified development records.
5. Present the project, proposed options and relevant access effects. Immediately before starting a terminal, recheck the selected programs and scoped environment. A visible CLI belongs to the user. Closing COG does not close it.

Each instrument can be `NOT_CHECKED`, `DISCOVERING`, `AVAILABLE`, `UNAVAILABLE`, `AUTH_REQUIRED`, `DEGRADED`, `FAILED` or `CANCELLED`. A temporary failure changes that instrument's status. Session metadata, sign-in and update checks are independent of local launch authorization. See the [compatibility matrix](COMPATIBILITY.md).

Native commands use individual arguments. A PowerShell script uses a quoted command with profiles disabled. A CMD launcher receives generated environment slots, quoted once, with delayed expansion disabled. Unsupported command shapes are rejected. The copyable PowerShell preview reconstructs the process and environment changes. COG runs internal probes with bounded output and deadlines. Its child-process lifetime controls apply to COG-owned checks and private operations, separate from visible engineering sessions.

## Installation and development share one selection

`InstallStore` owns the version receipts, active selections, transaction journal and history. `DevelopmentRegistry` records discovered tools, local selections, project profiles and measured results. Its projection includes managed receipts and existing system tools. Both coordinate writes through the profile's installation lock. Existing third-party registries remain read-only inputs.

A project request goes through static analysis and the development resolver, then the installation planner for supported products. The planner sorts dependencies, checks constraints, reuses healthy components and estimates disk use. The human reviews the proposed changes before execution. Publishers, checksums and runtime tests vary by product. The [installation guide](INSTALLATION.md) describes the delivery channels.

Each managed component is staged and verified before activation. A failed component can leave earlier verified dependencies available. An interrupted transaction is visible on the next run. Changes made by external installers have their own recovery boundaries. See [recovery](RECOVERY.md).

## Adding a provider

1. Register a stable, case-sensitive provider ID in [DevelopmentCatalog](../src/COG.Core/Development/DevelopmentCatalog.cs). Define names, documentation, diagnostic arguments, activation and dependencies. Keep different tools and alternate versions distinct.
2. Add bounded passive search roots or package metadata to the appropriate source. Establish a trusted publisher, matching fingerprint or explicit review before any program starts. Do not execute provider scripts from imported data.
3. Add a disposable verification workload only when a specific outcome can be checked. Record the exact level achieved and every relevant input. Re-scan and invalidate previous evidence after the tool or its dependencies change.
4. Add installation or repair support separately, with official sources, integrity checks, cancellation, ownership checks and recovery. An identification-only provider is valid.
5. Extend the isolated and live suites, then regenerate the [provider table](PROVIDERS.md). Keep raw reports private. Public reports have their own restricted fields.

For storage and consent boundaries, see [configuration](CONFIGURATION-FORENSICS.md) and [security](SECURITY.md).
