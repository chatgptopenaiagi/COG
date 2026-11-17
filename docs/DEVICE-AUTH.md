# Native device authentication

COG 2.0.0 retains the 1.1.0 port of the operator-confirmed clean login script into compiled C# and WPF. End users select LOGIN WITH CHATGPT in COG; no development or repair script is required.

The coordinator freezes the Codex home and executable paths, checks existing authentication and starts one official device-login process. Standard output and error are drained independently. A streaming ANSI state machine handles sequences split across reads. The bounded parser accepts a stand-alone or explicitly labeled nine-character uppercase alphanumeric code, optionally formatted XXXX-XXXXX. Only the first code of that attempt is retained; arbitrary subprocess output is discarded.

The dialog uses a 48-point monospace display. Copy Code is explicit. COG clears its copied value after 30 seconds or on completion if the clipboard remains unchanged. Open Authorization Page uses the selected, confirmed Ungoogled Chromium and the fixed official device URL. No default-browser fallback is used.

Show PowerShell Terminal launches verified PowerShell 7.7+ and waits for the installed COG executable's native viewer. A random, current-user-only named pipe transfers only the current code and allowlisted state. Codes are never command arguments or temporary scripts. The visible console is cleared/closed when the attempt ends.

Success requires both successful login-process exit and ChatGPT status from the official CLI in the same home/storage context. Existing ChatGPT authentication starts no new login. Cancellation, failure, expiry and unknown status cannot claim success. Retry starts a new attempt; API-key and device login share the overlap guard.

For controlled verification, run COG.exe --device-login --codex-home with a separate absolute directory argument. This opens the same compiled dialog without changing saved settings. The home must differ from the configured working home. This mode uses file credential storage and a new Chromium profile under that home, preserving the working environment. The operator completes authorization.

COG keeps temporary codes in memory only, excluding them from activity logs, settings, vault, reports and Git. Managed strings cannot guarantee forensic memory erasure. The official CLI owns authentication persistence and Chromium owns browser data. Uninstall retains those user-owned locations.

The state sequence includes NOT LOGGED IN, STARTING LOGIN, WAITING FOR CODE, CODE READY, WAITING FOR HUMAN AUTHORIZATION, VERIFYING LOGIN, AUTHENTICATED, EXPIRED, CANCELLED and FAILED. An initial checking state and an already-authenticated outcome avoid unnecessary authentication replacement. If output changes and no recognizable code arrives within 45 seconds, the attempt ends as failed with a readable explanation; raw output is not displayed or persisted. Overall authorization also has a deadline. No retry starts without a new user action.
