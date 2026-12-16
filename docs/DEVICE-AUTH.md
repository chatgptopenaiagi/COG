# Sign in to the official Codex CLI

Installation and authentication are separate. The CLI handles sign-in and stores its own credentials. COG uses the selected CLI's supported [authentication commands](https://learn.chatgpt.com/docs/auth) and a single Codex home for each attempt.

## First check your status

Open **Authentication → Verify status**. Confirm that the displayed home is the one you want. If you are connected, leave it in place. If the check timed out or the output was unfamiliar, the result is unknown. A failed check is insufficient reason to sign out, move a profile or replace credentials.

COG supports the following flows when the selected CLI advertises them.

### Device code

1. Choose **Device code**, then **Sign in with ChatGPT**. Review the Codex home and confirm.
2. COG checks status first. For an existing ChatGPT login, ordinary sign-in stops there. Otherwise the CLI requests a code. COG displays only the parsed code and status.
3. Choose **Open Authorization Page** or visit the [official device page](https://auth.openai.com/codex/device) on your own browser or device. Enter only the code you just requested. Confirm the account and authorization on OpenAI's page. Never send anyone a code.
4. Return to COG. After successful authorization COG checks the official login status again in the same home. If a code expires, close the attempt and start another one. Device authorization must be permitted for your account or organization.

COG requests Windows capture exclusion for the code dialog and stops before requesting a code if the call fails. Keep screen sharing and recording off. **Copy Code** uses a temporary clipboard entry and attempts to clear its own unchanged content after 30 seconds or earlier at the end of the attempt. Other clipboard readers can retain it. With an available PowerShell viewer, **Show PowerShell Terminal** displays only the temporary code, URL and limited state. That separate terminal is visible to anyone watching the screen. It receives data over a current-user pipe.

The device browser can be selected in **Settings**. Edge is preferred when found. Chrome, Chromium, Ungoogled Chromium, Brave and Firefox are distinct. Chromium-family device launches use a COG profile directory. Firefox and Windows default handling can use an existing profile. COG never installs a browser or reads browser cookies. Browser profiles can contain login state and must stay private.

### Windows default browser

Select **Windows default browser** and approve startup. The CLI opens its own sign-in flow using your Windows HTTPS default. The preferred device-code browser does not change Windows defaults. Finish any prompts in the browser or CLI. Cancelling COG's wait leaves an independently visible terminal and browser under your control.

### API key

In **Expert → Credential vault**, save or select an OpenAI API key. Choose **Use selected OpenAI API key for Codex** and approve the selected home. COG sends the key to the official CLI through standard input. It does not place the key in a launch argument or preview. The CLI then manages its own stored authentication. Access and usage charges follow your OpenAI Platform account. Never enter a ChatGPT password in the vault.

### Change or end an account

**Change account** asks for a fresh authorization, including when a device-code status check already reports a ChatGPT login. Select the account on the official page. COG confirms the authentication method and cannot establish which account you chose. Check it in Codex. There is no automatic logout first.

**Sign out** requires an explicit confirmation and calls the supported CLI logout operation. This can affect other applications using the same home. Do not do it merely to rerun an installation check. COG does not import, export, repair or restore `auth.json`.

See [Security](SECURITY.md), [Troubleshooting](TROUBLESHOOTING.md) and [Verification](VERIFICATION.md). Real account enrollment, account changes and logout were deliberately excluded from release automation.
