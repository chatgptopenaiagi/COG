# COG 2.0.0 test results

Final acceptance uses compiled installed assemblies and the actual installed executable, with isolated application/test directories. The working installation is preserved. Reports contain synthetic test names, booleans and sanitized outcomes; private paths and authentication data remain under ignored artifacts.

| Suite | Passed | Evidence |
|---|---:|---|
| Installed core regression and failure recovery | 175 | [Core](verification/guardian-core-installed-tests.json) |
| Installed native device/Guardian/Recovery GUI | 65 | [GUI](verification/guardian-ui-installed-tests.json) |
| Actual installed executable and Codex terminal | 15 | [Executable](verification/guardian-executable-tests.json) |
| Different ordinary account: vault ACL and DPAPI | 4 | [Cross-account](verification/guardian-cross-account-tests.json) |
| Final installer/uninstaller and preservation | 16 | [Lifecycle](verification/guardian-installer-tests.json) |
| Artifact/version/runtime/payload checks | 9 | [Artifacts](verification/guardian-final-artifacts.json) |
| Publication scanner self-tests | 4 | [Audit tests](verification/publication-audit-tests.json) |
| Corrected direct/COG workspace writes | 3 | [MXC comparison](verification/guardian-permission-mxc.json) |

Total: 291 named passing functional/package/security checks. The additional preservation report has 11 passes and one FAILED browser-settings byte comparison, explicitly accepted by the owner for beta publication only. The [default-backend comparison](verification/guardian-permission-default.json) deliberately retains the two failed file-creation outcomes that motivated the fix; those are not relabeled as passes. [Authentication and live model evidence](verification/guardian-auth-acceptance.json) separately records same-home ChatGPT status, native dialog verification and exact-file live task acceptance.

Human evidence: the operator previously confirmed successful official browser authorization through the 1.1.0 native flow. No independent beginner usability study or fresh 2.0 human authorization is claimed. A repeatable simulated journey, real terminal launch and live model-created file provide current automated evidence.

The [configuration review](verification/guardian-config-investigation.json) is resolved: only the official CLI tooltip counter changed, confirmed by exact original-hash reconstruction. The [browser review](verification/guardian-browser-review.json) remains unresolved and its raw hash comparison remains FAILED. [Owner beta authorization](verification/guardian-beta-decision.json) accepts that specific observation without waiving other gates. Credentials, vault, shortcuts and the working installation retained their baselines. An initial concurrent console/GUI run failed; the independent complete installed GUI rerun passed all 65 checks.

Failure coverage includes missing/mismatched tools, missing PATH, login and code expiration, ANSI output, browser absence, GitHub auth absence, vault denial, malformed settings, low disk, process/pipe timeouts, child lifetime, overlapping login, stale recovery previews, rollback, unknown code output and requested/effective permission mismatch. Exact file contents are required for write success; exit code zero alone is insufficient.
