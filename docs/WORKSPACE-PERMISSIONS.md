# Windows workspace access

COG proposes **workspace-write** and **on-request** when the selected CLI advertises both. Read the actual command before you confirm. The options come from [Codex CLI help](https://learn.chatgpt.com/docs/developer-commands?surface=cli) and [Codex permissions](https://learn.chatgpt.com/docs/permissions). Effective access also depends on the loaded profile, saved session, managed policy, Windows permissions and sandbox support.

## What each choice changes

| Launcher choice | Effect |
|---|---|
| Use Codex default | Omit that option. Codex applies its effective configuration or the session's saved behavior. |
| `read-only` | Request a sandbox that prevents ordinary file writes. |
| `workspace-write` | Permit edits in the workspace and other approved writable roots. Network and out-of-scope access still depend on policy. |
| `danger-full-access` | Remove filesystem sandbox restrictions. Commands run with the Windows user's permissions. The approval policy remains separate. |
| `on-request` | Codex can request approval when needed. |
| `never` | Codex cannot ask for approval. Actions disallowed by other policy may fail. |
| Automatic approval review | Where offered, ask Codex to review approval requests automatically under workspace-write for this conversation. Check the CLI's terms and account eligibility. |
| Bypass sandbox and approvals | Disable both protections for the invocation. This is dangerous. Use only in an independently isolated environment. |

COG checks each switch against the selected command, including resume and fork. For new sessions the project supplies the process directory and, where supported, `--cd`. For resume and fork, Codex controls saved workspace roots. The process directory can scope its picker. Review the saved session and requested access before continuing.

A launch always needs human authorization. Sensitive choices require additional confirmation. COG does not request Windows elevation to launch Codex. Changing login, granting Windows permissions, selecting a sandbox and authorizing an individual action have different effects.

## Investigate a read-only workspace

1. Confirm the project folder, selected CLI, profile and requested access in **Launcher → Preview exact command**. If the project itself is read-only, check its owner and location.
2. In **Expert → Guardian**, choose **Check workspace context** if available. A supported local CLI diagnostic reports the context it can establish. An unknown result is inconclusive.
3. On compatible CLI releases, **Recovery** offers a Windows workspace test. Inspect the preview. It requests a small disposable subdirectory inside the selected project, checks local write access and tests an isolated Codex sandbox write. The temporary probe is separate from application files. A failed check must not enable an override.
4. Only after successful verification can COG retain a preference for a per-invocation `windows.sandbox=mxc` override. Review it in **Settings**. It applies to eligible new workspace-write sessions. Turn the option off or restore the earlier COG setting to return to the CLI's choice.

The compatibility gate for this diagnostic is deliberately narrow. Desktop app execution aliases, packaged shells and security policies can behave differently inside a sandbox. The diagnostic can use the built-in Windows PowerShell executable for its controlled check. The preview identifies the program used. COG does not rewrite Codex's global sandbox configuration, change filesystem ACLs or disable Windows security. See [Compatibility](COMPATIBILITY.md) and [Verification](VERIFICATION.md).
