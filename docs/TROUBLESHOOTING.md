# Troubleshooting COG for Windows

Start with the individual item that needs attention. **Expert → Diagnostics** shows each check separately. You can cancel or retry a selected check. A missing browser, development registry, GitHub account or editor does not need to be fixed to open a verified native CLI.

## Getting started

| What you see | What to do |
|---|---|
| COG does not start from the ZIP | Extract the entire archive to a local folder. Check the release digest. Try the self-contained EXE from the same release. The tested platform is Windows 11 x64. |
| Windows warns about an unknown publisher | The COG application and setup are unsigned. Confirm you have the original release and compare checksums. Follow your organization's software approval policy. |
| Installation Center opens first | Choose **Use existing installations** to review your tools, **Install Codex CLI** for a terminal, or **Install complete Codex environment** for a terminal plus the ACP adapter. |
| You are offline | Keep using local discovery, verified tools, recovery and local checks. Retry package lookups, authentication or updates after reconnecting. Codex itself may require network access. |
| Codex works in a different terminal, but the field stays empty | Revalidate compatibility. Look for an unreviewed launcher, missing Node runtime or a broken npm wrapper. Use **Installation Center → Advanced configuration → Select existing program** for a trusted existing copy. You can also review the executable in Settings. |
| PowerShell is blank | Select the actual `pwsh.exe` installation if available. A WindowsApps alias can point at an application package. Windows PowerShell, Command Prompt and Windows Terminal are separate programs. Automatic mode can open a native CLI without PowerShell 7. |
| A tool is located but was never started | Check the publisher and source. An explicitly reviewed executable must continue to match its digest. For a changed private runtime, use verification or recovery. |
| A project path fails | Select an existing local directory that your Windows account can access. Retry with Automatic terminal mode. Some hosts cannot represent semicolons, quotes or line breaks in certain arguments. |
| A switch disappeared after an update | Check the selected version and **Revalidate compatibility**. Review the [CLI matrix](COMPATIBILITY.md). COG omits options it cannot verify. |

## Installation or update failed

**If the download finished and you still see Validating**, COG may be checking thousands of unpacked files and testing the program in a separate process. The transfer speed disappears when the download ends. A large SDK can take several minutes to verify. Use **Cancel** if you need to stop, then review the operation in the installation history. Leave the staging directory intact until recovery finishes.

- **Connection, proxy or timeout**. Check Windows network and proxy settings. Retry the original operation when the publisher is accessible. COG can reuse a verified download or resume a supported partial transfer. Avoid downloading an unsigned substitute.
- **Package failed verification**. Stop and review the source, version and expected evidence. A failed digest, signature or archive check blocks activation. Do not edit the manifest or rename an unverified download to bypass verification.
- **Low disk space**. Check space on both the profile drive and the runtime drive. An archive can expand substantially. Use **Clear completed downloads** to review cache entries, or choose another location for new versions. Do not delete the previous working runtime.
- **Interrupted setup**. Open **Advanced configuration → Recover interrupted setup**. Inspect the recorded stage and the active version. A completed dependency may still be useful even after a later component failed. [Recovery](RECOVERY.md) lists rollback boundaries.
- **An active process or dependency blocks a change**. Leave it running until its owner is finished. Recheck processes and dependents. For private tools, activate and verify a compatible replacement before removing an older runtime.
- **No update command**. An executable path alone cannot establish installation ownership. Verify the channel, use the original manager, or install an independent private version. A version pin or ignored release can suppress an offer.
- **JDK or a batch tool fails in one folder**. Some Windows vendor launchers fail on paths containing characters outside the active system code page. Gradle and Kotlin wrappers also have shell punctuation constraints. Choose a short, writable, plain ASCII location for new runtimes. Your projects can stay where they are.
- **A component requires an external installer**. Review the publisher's prompts, license and restart requirements. COG cannot guarantee rollback of Visual Studio, WinGet, Rustup or Android SDK changes. After the external process finishes, rediscover the tools and rerun the test.

## Sign-in, sessions and editors

**Installed but signed out** is a valid state. Use [Authentication](DEVICE-AUTH.md) and check the selected home. When a device code expires, cancel and request a new one. Do not share a code or attach the authentication file to a report.

If the session list is empty, check the selected CLI, Codex home and account. Use **Clear selection** and the official session picker where available. Supporting processes and live session counts can differ. COG does not reconstruct conversations from private files.

If ACP initialization fails, check Node and the adapter's Codex requirement. Test the adapter's default dependency first. An external CLI override can fall outside the declared range. A successful handshake does not prove that an editor loaded its configuration. Close the IDE before editing, review its integration entry and test it again after changing a managed version.

## Project or hardware checks

- A project can require a particular CMake, Java, NDK or .NET SDK version. Inspect **Development → Project** before choosing a system-wide default. Prefer a side-by-side version and project-specific activation.
- A partial Android directory can coexist with a usable NDK. Conflicting package revision files require a package-manager review. Keep working SDKs, system images and virtual devices intact.
- A Rustup proxy can be a valid link. Verify the active toolchain and installed targets. A desktop build alone cannot establish Android compatibility.
- Device discovery, driver status, compilation, execution and real-device validation are separate results. Review a Windows device warning separately from a successful workload on a different GPU.
- For unexpected workspace permissions, see [workspace checks](WORKSPACE-PERMISSIONS.md). Avoid broadening access to work around an unrelated failure.

## Sharing a report

Use **Diagnostics → Export sanitized JSON** or **Development → Reports & recovery → Public shareable report**. Include the action, version and outcome. Review the report before sharing. Leave out personal paths, terminal captures, prompts, account data, private inventories and backups.
