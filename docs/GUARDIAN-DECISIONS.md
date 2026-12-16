# Understanding Guardian

Open **Expert → Guardian → Check now** for a one-time check. Choose **Monitoring settings** and enable **Monitor while COG is open** for periodic checks. The default interval is two minutes. Choose 30 to 3,600 seconds and review the settings change. The monitor runs only while COG is open and skips overlapping checks.

## Read the individual findings

| Finding | What it establishes | Next step |
|---|---|---|
| Codex runs, but a PATH entry is absent | A verified absolute path can work in COG even when a new terminal cannot find the command. | Keep the current selection unless you also want external terminal access. |
| Several launchers found | A machine can have a private version, a system copy and several npm wrappers. COG groups recognized wrappers by package. | Review source and version under Diagnostics before changing the selection. |
| Codex version changed | The last observed version differs from the current check. | Let capability detection finish. Recheck the launch options before starting a new session. |
| PowerShell, browser, Git or GitHub unavailable | Features that require that program may need attention. | Use the native launcher or install only what your workflow needs. |
| Authentication requires attention | The CLI has reported a missing sign-in, or COG could not verify the selected home. | Run **Authentication → Verify status**. Avoid changing accounts while others depend on that home. |
| Workspace access unknown | No supported workspace check has established the effective permission. | See [workspace access](WORKSPACE-PERMISSIONS.md). |
| Configuration changed | An in-memory comparison detected different bytes. This can include harmless terminal preferences. | Review the named settings and the actual behavior. [Configuration comparison](CONFIGURATION-FORENSICS.md) explains the limits. |
| Previous startup interrupted | A COG startup marker remained. | Review settings and recent diagnostics. Confirm the startup recovery only after checking the cause. |
| Development tool missing or stale | The selected path or previously recorded evidence needs rechecking. | Use **Development → Discover tools**, inspect alternatives and verify the selection before repair. |

A check that hasn't run is **not checked**. A confirmed problem gives a finding and, when possible, a recovery choice. **Review selected recovery** opens the plan. It never gives approval by itself.

## Resource readings

- CPU is sampled from Windows system times. A busy compiler can legitimately use all available CPU.
- RAM uses Windows physical-memory readings. Disk space is sampled for the selected volume. A warning appears for less than 512 MiB of available memory or space. Package setup calculates its own, often larger, space budget.
- Guardian shows utilization and video memory from a supported NVIDIA reading. **Development → Read hardware** can identify several adapters, driver status and dedicated memory separately. Missing telemetry remains unknown.
- The dispatch time measures one WPF dispatcher round trip. It does not measure model speed or the state of a coding task.
- **Sessions → Refresh processes** can distinguish recognized CLI, app-server and adapter processes from helpers. A process count cannot establish the number of human conversations.

A hardware warning on one adapter does not invalidate a successful computation on another. A GPU calculation needs a separate functional test. COG never replaces a driver, restarts an engineering process or restarts Windows as a Guardian response.

## Privacy and troubleshooting

Technical details can include local paths and the active GitHub account. Use **Diagnostics → Export sanitized JSON** to share a problem report. Avoid posting a screenshot of private details. For selective restoration and encrypted copies, see [recovery](RECOVERY.md).
