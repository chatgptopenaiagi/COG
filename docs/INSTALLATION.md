# Installation and removal

COG 2.0.0 targets Windows 11 x64 and ships a self-contained .NET 10.0.15 WPF runtime. PowerShell 7.7+, official Codex CLI and Ungoogled Chromium are external dependencies; working installations are reused. Git and GitHub CLI are needed for GitHub functions. No Microsoft Store, ChatGPT Desktop, Python, Node.js or web server is required by COG itself. A separately chosen Codex distribution may have its own requirements.

The normal per-user installation directory is `%LOCALAPPDATA%\Programs\COG`. Preferences and encrypted vault remain in `%LOCALAPPDATA%\COG`. Codex authentication stays in Codex's selected credential mechanism. COG creates desktop and Start menu shortcuts and an uninstaller. No silent privilege elevation occurs.

The installer is unsigned. Verify its SHA-256 against the release checksums. No Windows SmartScreen approval or independent certification is claimed.

Uninstall COG through Windows installed applications or its uninstaller. Application files and shortcuts are removed. User-owned settings, vault, diagnostic history, browser profile and Codex homes are deliberately retained. Removing these data files is a separate user decision.

Engineering validation uses `/COGVALIDATION=<32 lowercase hex characters>` with `/DIR=%LOCALAPPDATA%\COG-Validation\<same id>`. This gives a separate AppId and shortcut name and refuses a mismatched target. Test profiles are separate as well. The working installation is preserved throughout release tests.
