# COG 1.1.0 engineering report

The existing WPF/.NET project was extended with native visual device authentication, not recreated. Healthy PowerShell, official Codex CLI, Chromium, GitHub CLI and packaging installations were reused. The unavailable .NET 10 SDK pin was updated to installed SDK 11.0.100; the executable remains a self-contained .NET 10 Windows application.

New components are the streaming ANSI/code parser and state machine in DeviceLogin.cs, the current-user-only pipe/native console viewer in DeviceCodeTerminal.cs, and DeviceLoginWindow. The existing coordinator provides the shared login gate. Existing vault storage and settings formats were preserved.

Tests identified and corrected case-sensitive code-label handling and visible-console process lifetime. All final suites pass. The installer payload was tested through installed assemblies, real native authorization, installation and uninstallation. Human browser approval and automatic CLI verification are separate evidence. See TEST-RESULTS.md.

Validation uses a distinct application ID, directory and shortcuts, allowing the actual installer to be exercised without replacing working COG 1.0.0. After validation uninstall, original file hashes and ChatGPT status remained unchanged, and the original registration still points to the working installation.

Deliverables are artifacts/publish-1.1.0/COG.exe, artifacts/release/COG-Setup-1.1.0-win-x64.exe, its identical COG-Setup.exe alias, the source archive and checksum manifest. The original installer is retained in artifacts/rollback-1.0.0. Publication is guarded by the final preflight.

No ChatGPT Desktop integration, Edge fallback, credential copying, password collection or automated browser approval was introduced. Real device codes, private test-home paths and authentication files are excluded from public source and evidence.
