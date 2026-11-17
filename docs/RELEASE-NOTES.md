# COG 1.1.0

Device login is built into the Windows executable: a large ANSI-free code, Copy Code, Open Authorization Page in selected Ungoogled Chromium, and a visible PowerShell 7.7+ clean-code terminal. No external authentication repair script is required or included.

The native flow recognizes existing authentication, prevents overlapping attempts, handles cancellation/expiry/failure/retry, and verifies official CLI status in the same Codex home. Temporary codes are cleared from the UI and COG-owned clipboard and excluded from application logs/configuration. Existing vault and authentication behavior remain intact.

180 final assertions passed: 94 installed-core regression, 37 installed native-dialog, 10 installed main-window, 16 installer/uninstaller, 10 real-flow, 9 artifact and 4 publication-audit checks. The operator completed browser authorization; the native dialog and independent same-home CLI check reported ChatGPT authentication with exit code 0. Existing credentials and the working installation were preserved.

Built with .NET SDK 11.0.100, retaining the self-contained .NET 10 Windows target. Verify the installer using SHA256SUMS-1.1.0.txt. The installer is unsigned. Live model requests, live API-key replacement, second-user DPAPI rejection and standard-browser end-to-end sign-in were not tested.

See [test provenance](https://github.com/chatgptopenaiagi/COG/blob/main/docs/TEST-RESULTS.md) and [security notes](https://github.com/chatgptopenaiagi/COG/blob/main/docs/SECURITY.md).
