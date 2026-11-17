# Guardian architecture decisions

COG 2.0 extends the existing WPF executable and COG.Core library. Authentication, ANSI parsing, current-user DPAPI vault format, official CLI processes and Inno Setup remain in place. Conceptual modules are UI, Core, Authentication, Guardian, Recovery, Vault, Diagnostics and Integrations; additional assemblies and frameworks are unnecessary.

Guardian probes selected tools with deadlines and a non-overlap gate. Hidden probe/login processes use a private Windows job to bound child lifetimes. Monitoring is opt-in. Browsers and repository connectivity are tested only through explicit actions. Paths and account identity appear locally in Expert Mode; persistent diagnostics accept enums only and exported findings omit arbitrary descriptions.

Recovery plans freeze proposed settings and their source fingerprint. A changed source invalidates approval. Scoped COG configuration writes use atomic replacement and encrypted current-user backups with ten-file retention. Post-write verification failures restore the prior bytes when no competing change occurred. Login uses official tools and cannot be rolled back by importing credentials. PATH and wrapper repairs select an absolute executable for COG; they leave global PATH and installed wrappers intact.

The existing vault ciphertext format is retained. New backups are explicit and encrypted, with current-user limitations. Cross-account tests use synthetic data under a temporary ordinary Windows account; owner secrets are never copied for testing.

`--profile <absolute-folder>` isolates COG preferences, diagnostic history, vault and browser profile. It does not change CODEX_HOME unless selected in that profile. Profile-specific single-instance locks allow isolated installed acceptance without closing the working installation. A startup marker detects interrupted sessions; unreadable settings use in-memory defaults until an authorized repair.

Beginner and Expert modes share a session. Full access is a per-launch choice cleared on mode changes and after use. Configurable model/profile identifiers and no-alt-screen become individually quoted official CLI arguments. No arbitrary PowerShell command field is offered.

Build SDK 11.0.100 targets net10.0-windows and publishes the existing self-contained .NET 10 Windows runtime. The stable 1.1.0 Git tag/release remains intact. Version 2.0 is developed on v2-guardian and installed under a unique validation AppId before publication.


The Windows permission investigation added one scoped recovery recipe. COG can explicitly select MXC per child command after an exact-file sandbox probe and effective-context verification. This preference defaults off and never changes the user's Codex config.toml. See WORKSPACE-PERMISSIONS.md for controlled direct-versus-COG evidence.

Configuration fingerprints are session-local and read-only. A changed file is reported separately from corruption; only recognized nonsecret setting groups are named. See [configuration investigation](CONFIGURATION-FORENSICS.md). Official interactive Codex may save its own presentation preferences in its selected home. Engineering GUI acceptance therefore requires a separate, previously authorized Codex home and never copies credentials.
