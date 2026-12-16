using Cog;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static class GuardianTests
{
    public static async Task Run(string root, string shell, Action<string, bool> check)
    {
        var healthy = new HealthSnapshot { CodexAvailable = true, CodexVersionValid = true, CodexOnPath = true, CodexInstallations = 1, PowerShellValid = true, BrowserValid = true, Authentication = AuthState.ChatGpt, GithubAuthenticated = true, GitConfigured = true, HomeAccessible = true, SettingsValid = true, VaultAccessible = true, AvailableMemory = 4UL * 1024 * 1024 * 1024, FreeDisk = 4L * 1024 * 1024 * 1024, ComponentsPresent = true, WorkspacePermission = WorkspacePermission.WorkspaceWrite };
        check("Guardian healthy snapshot is ready", GuardianEngine.Diagnose(healthy).All(f => f.Status == HealthStatus.Ready));
        string configHome = Path.Combine(root, "config-observation"); Directory.CreateDirectory(configHome);
        string configPath = Path.Combine(configHome, "config.toml");
        string configText = "model = \"synthetic\"\n[tui.model_availability_nux]\n\"synthetic-model\" = 1\n[private]\nprivate_label = \"COG_SYNTHETIC_CONFIG_SECRET\"\n";
        File.WriteAllText(configPath, configText);
        var tracker = new ConfigurationChangeTracker();
        check("Configuration observation starts with an explicit session baseline", tracker.Observe(configHome).State == ConfigurationChangeState.Baseline);
        check("Unchanged configuration is recognized", tracker.Observe(configHome).State == ConfigurationChangeState.Unchanged);
        File.WriteAllText(configPath, configText.Replace("= 1", "= 3"));
        var changedConfig = tracker.Observe(configHome);
        check("Native tooltip counter change is presentation-only", changedConfig.State == ConfigurationChangeState.Changed && changedConfig.PresentationOnly && changedConfig.Keys.SequenceEqual(["tui.model_availability_nux"]));
        healthy.Configuration = changedConfig;
        var configFinding = GuardianEngine.Diagnose(healthy).Single(f => f.Check == HealthCheck.ConfigurationChanged);
        check("Configuration change is distinct from corruption and has no automatic repair", configFinding.Status == HealthStatus.Changed && configFinding.Recovery is null && configFinding.Explanation.Contains("No repair is required"));
        healthy.Configuration = new(ConfigurationChangeState.Baseline, []);
        File.AppendAllText(configPath, "private_password = \"COG_SYNTHETIC_CONFIG_SECRET_TWO\"\n");
        changedConfig = tracker.Observe(configHome);
        check("Unknown configuration edits withhold private keys and values", !changedConfig.PresentationOnly && !changedConfig.Explain().Contains("private_password") && !changedConfig.Explain().Contains("COG_SYNTHETIC_CONFIG_SECRET"));
        string observedBytes = File.ReadAllText(configPath); tracker.Observe(configHome);
        check("Configuration diagnostic never rewrites the observed file", File.ReadAllText(configPath) == observedBytes && Directory.GetFiles(configHome).Length == 1);
        File.WriteAllText(configPath, new string('x', 256001));
        check("Oversized configuration remains unverified without crashing", tracker.Observe(configHome).State == ConfigurationChangeState.Unavailable);
        File.WriteAllText(configPath, configText);
        check("Failed comparison retains the original baseline", tracker.Observe(configHome).State == ConfigurationChangeState.Unchanged);
        check("Changing Codex home establishes a separate baseline", tracker.Observe(Path.Combine(root, "other-config-home")).State == ConfigurationChangeState.Baseline);
        (string Name, Action<HealthSnapshot> Change, HealthCheck Check, RecoveryRecipe? Recipe)[] scenarios =
        [
            ("Codex missing", s => s.CodexAvailable = false, HealthCheck.CodexExecutable, RecoveryRecipe.CommandWrapper),
            ("Codex version mismatch", s => s.CodexVersionValid = false, HealthCheck.CodexExecutable, RecoveryRecipe.CommandWrapper),
            ("PowerShell version mismatch", s => s.PowerShellValid = false, HealthCheck.PowerShellExecutable, RecoveryRecipe.PowerShellSelection),
            ("PATH missing", s => s.CodexOnPath = false, HealthCheck.CodexPath, RecoveryRecipe.CodexPath),
            ("Authentication expired", s => s.Authentication = AuthState.Unauthenticated, HealthCheck.Authentication, RecoveryRecipe.CodexLogin),
            ("Browser missing", s => s.BrowserValid = false, HealthCheck.BrowserExecutable, RecoveryRecipe.BrowserPath),
            ("GitHub authentication unavailable", s => s.GithubAuthenticated = false, HealthCheck.GithubAuthentication, RecoveryRecipe.GithubLogin),
            ("Vault access denied", s => s.VaultAccessible = false, HealthCheck.VaultAccess, null),
            ("Damaged settings", s => s.SettingsValid = false, HealthCheck.Settings, RecoveryRecipe.DamagedSettings),
            ("Insufficient disk", s => s.FreeDisk = 1, HealthCheck.Disk, null),
            ("Multiple Codex installations", s => s.CodexInstallations = 3, HealthCheck.CodexVersions, RecoveryRecipe.CodexConflict),
            ("Unavailable home", s => s.HomeAccessible = false, HealthCheck.HomeAccess, RecoveryRecipe.ConfigurationAccess),
            ("Failed startup", s => s.PreviousStartupFailed = true, HealthCheck.Startup, RecoveryRecipe.Startup),
            ("Installation registration conflict", s => s.InstallationConflict = true, HealthCheck.InstallationState, RecoveryRecipe.Startup),
            ("Requested workspace write becomes read-only", s => s.WorkspacePermission = WorkspacePermission.ReadOnly, HealthCheck.WorkspacePermissions, RecoveryRecipe.WorkspacePermissions)
        ];
        foreach (var scenario in scenarios)
        {
            var snapshot = JsonSerializer.Deserialize<HealthSnapshot>(JsonSerializer.Serialize(healthy))!; scenario.Change(snapshot);
            var finding = GuardianEngine.Diagnose(snapshot).Single(f => f.Check == scenario.Check);
            check("Failure diagnosis: " + scenario.Name, finding.Status == HealthStatus.NeedsAttention && finding.Recovery == scenario.Recipe && finding.Explanation.Length > 20);
        }
        string profile = Path.Combine(root, "guardian-profile"); Directory.CreateDirectory(profile);
        var store = new SettingsStore(profile); var settings = new Settings { PowerShellPath = shell, WorkingDirectory = root, CodexHome = Path.Combine(root, "guardian-home") }; Directory.CreateDirectory(settings.CodexHome);
        string fixture = Path.Combine(root, "guardian-cli.ps1"); File.WriteAllText(fixture, "param([Parameter(ValueFromRemainingArguments=$true)][string[]]$Rest)\nif($Rest -contains '--help'){Write-Output 'Usage: codex [OPTIONS]';exit 0};if($Rest -contains '--version'){Write-Output 'codex-cli 0.169.0';exit 0};Write-Output 'Not logged in';exit 1"); settings.CodexPath = fixture;
        check("Monitoring and expert access are opt-in", !settings.MonitorEnabled && !settings.ExpertMode && !AdaptiveTests.Terminal(settings, false).ArgumentList.Last().Contains("danger-full-access"));
        check("Effective read-only context parsed", WorkspacePermissions.ParseContext(new(0, "sandbox_mode` is `read-only`")) == WorkspacePermission.ReadOnly);
        check("Effective workspace context parsed", WorkspacePermissions.ParseContext(new(0, "sandbox_mode` is `workspace-write`")) == WorkspacePermission.WorkspaceWrite);
        check("Unrecognized permission format remains unknown", WorkspacePermissions.ParseContext(new(0, "future format")) == WorkspacePermission.Unknown);
        check("Failed debug command cannot claim write access", WorkspacePermissions.ParseContext(new(1, "sandbox_mode` is `workspace-write`")) == WorkspacePermission.Unknown);
        var mxc = settings.Snapshot(); mxc.UseMxcSandbox = true;
        check("MXC is a per-command override retaining workspace restriction", AdaptiveTests.Terminal(mxc, false).ArgumentList.Last().Contains("windows.sandbox=mxc") && AdaptiveTests.Terminal(mxc, false).ArgumentList.Last().Contains("workspace-write") && !AdaptiveTests.Terminal(mxc, false).ArgumentList.Last().Contains("danger-full-access"));
        check("MXC is not silently selected", !settings.UseMxcSandbox && !AdaptiveTests.Terminal(settings, false).ArgumentList.Last().Contains("windows.sandbox"));
        store.Save(settings); string before = store.Fingerprint;
        string permissionCli = Path.Combine(root, "permission-cli.ps1");
        File.WriteAllText(permissionCli, """
            param([Parameter(ValueFromRemainingArguments=$true)][string[]]$Rest)
            if($Rest -contains 'prompt-input'){Write-Output 'sandbox_mode` is `workspace-write`';exit 0}
            if(Test-Path -LiteralPath (Join-Path $env:CODEX_HOME 'omit-write.marker')){exit 0}
            if($Rest -contains 'sandbox'){& (Join-Path $PSHOME 'pwsh.exe') -NoProfile -Command $Rest[-1];exit $LASTEXITCODE}
            Write-Output 'codex-cli 0.169.0';exit 0
            """);
        var permissionSettings = settings.Snapshot(); permissionSettings.CodexPath = permissionCli; permissionSettings.UseMxcSandbox = true;
        check("Scoped permission probe verifies exact file and removes fixtures", await WorkspacePermissions.VerifyMxc(permissionSettings) == WorkspaceProbeOutcome.Verified && !Directory.GetDirectories(root, ".cog-permission-check-*").Any());
        File.WriteAllText(Path.Combine(settings.CodexHome, "omit-write.marker"), "synthetic failure");
        check("Exit zero without the file fails workspace verification", await WorkspacePermissions.VerifyMxc(permissionSettings) == WorkspaceProbeOutcome.FileMissingOrIncorrect);
        var permissionRecovery = new RecoveryEngine(profile);
        check("Failed MXC verification preserves previous settings", !(await permissionRecovery.Execute(permissionRecovery.Prepare(RecoveryRecipe.WorkspacePermissions, permissionSettings), true)).Recovered && store.Fingerprint == before);
        File.Delete(Path.Combine(settings.CodexHome, "omit-write.marker"));
        check("Authorized MXC recovery verifies and saves only COG preference", (await permissionRecovery.Execute(permissionRecovery.Prepare(RecoveryRecipe.WorkspacePermissions, permissionSettings), true)).Recovered && store.Load().UseMxcSandbox && !File.Exists(Path.Combine(settings.CodexHome, "config.toml")));
        store.Save(settings); before = store.Fingerprint;
        var engine = new RecoveryEngine(profile);
        foreach (var recipe in Enum.GetValues<RecoveryRecipe>()) check("Recovery explanation and exact preview: " + recipe, engine.Prepare(recipe, settings).Explanation.Length > 30 && engine.Prepare(recipe, settings).Preview.Length > 30);
        var plan = engine.Prepare(RecoveryRecipe.PowerShellSelection, settings);
        check("Unauthorized repair preserves settings", !(await engine.Execute(plan, false)).Recovered && store.Fingerprint == before);
        var originalPlanShell = plan.Candidate.PowerShellPath; plan.Candidate.PowerShellPath = "changed";
        check("Recovery plan freezes proposed settings", plan.Candidate.PowerShellPath == originalPlanShell);
        settings.DarkTheme = !settings.DarkTheme; store.Save(settings);
        check("Stale recovery preview refuses writes", !(await engine.Execute(plan, true)).Recovered && store.Load().DarkTheme==settings.DarkTheme);
        foreach (var recipe in new[] { RecoveryRecipe.CodexPath, RecoveryRecipe.PowerShellSelection, RecoveryRecipe.CommandWrapper, RecoveryRecipe.CodexConflict, RecoveryRecipe.DamagedSettings, RecoveryRecipe.Startup })
            check("Verified scoped repair: " + recipe, (await engine.Execute(engine.Prepare(recipe, settings), true)).Recovered);
        var bad = settings.Snapshot(); bad.PowerShellPath = fixture;
        before = store.Fingerprint;
        check("Wrong PowerShell repair rejected before change", !(await engine.Execute(engine.Prepare(RecoveryRecipe.PowerShellSelection, bad), true)).Recovered && before == store.Fingerprint);
        string rollbackCli = Path.Combine(root, "rollback-cli.ps1");
        File.WriteAllText(rollbackCli, "param([Parameter(ValueFromRemainingArguments=$true)][string[]]$Rest)\nif($Rest -contains '--help'){Write-Output 'Usage: codex [OPTIONS]';exit 0};$counter=Join-Path $env:CODEX_HOME 'synthetic-probe.marker';if(Test-Path -LiteralPath $counter){exit 1};Set-Content -LiteralPath $counter -Value 'fixture';Write-Output 'codex-cli 0.169.0';exit 0");
        var rollbackSettings = settings.Snapshot(); rollbackSettings.CodexPath = rollbackCli;
        var frozen=engine.Prepare(RecoveryRecipe.CommandWrapper,rollbackSettings);
        check("Manual file review shows the exact digest",frozen.Preview.Contains(LauncherIdentity.Digest(rollbackCli)));
        File.AppendAllText(rollbackCli,"\n");
        check("Recovery rejects a changed executable before its first command",
            !(await engine.Execute(frozen,true)).Recovered && before==store.Fingerprint &&
            !File.Exists(Path.Combine(settings.CodexHome,"synthetic-probe.marker")));
        var rollback = await engine.Execute(engine.Prepare(RecoveryRecipe.CommandWrapper, rollbackSettings), true);
        check("Failed post-repair verification rolls back exact settings", !rollback.Recovered && rollback.RolledBack && before == store.Fingerprint);
        bad = settings.Snapshot(); bad.BrowserPath = fixture; bad.UngoogledConfirmed = true;
        check("Invalid browser repair preserves settings", !(await engine.Execute(engine.Prepare(RecoveryRecipe.BrowserPath, bad), true)).Recovered && before == store.Fingerprint);
        var browsers = Discovery.Browsers(); if (browsers.Count > 0) { settings.BrowserPath = browsers[0]; settings.UngoogledConfirmed = true; check("Verified browser selection repair", (await engine.Execute(engine.Prepare(RecoveryRecipe.BrowserPath, settings), true)).Recovered); }
        settings.CodexHome = Path.Combine(root, "new-home");
        check("Configuration recovery creates only selected empty home", (await engine.Execute(engine.Prepare(RecoveryRecipe.ConfigurationAccess, settings), true)).Recovered && Directory.Exists(settings.CodexHome) && !Directory.EnumerateFileSystemEntries(settings.CodexHome).Any());
        string sentinel = "COG_SYNTHETIC_PRIVATE_SETTINGS";
        File.WriteAllText(store.FilePath, "{malformed:" + sentinel);
        bool rejected = false; try { store.Load(); } catch (JsonException) { rejected = true; }
        check("Malformed settings fail clearly", rejected);
        check("Damaged settings recover after encrypted backup", (await engine.Execute(engine.Prepare(RecoveryRecipe.DamagedSettings, settings), true)).Recovered);
        check("Backups exclude plaintext malformed content", store.Backups().All(f => !Encoding.UTF8.GetString(File.ReadAllBytes(f)).Contains(sentinel)));
        string savedBackup = store.Backup()!; settings.DarkTheme = !settings.DarkTheme; store.Save(settings);
        store.Restore(savedBackup, true, store.Fingerprint);
        check("Settings restoration restores previous value", store.Load().DarkTheme != settings.DarkTheme);
        for (int i = 0; i < 12; i++) store.Backup(); check("Settings backup retention bounded", store.Backups().Count == 10);
        var history = new DiagnosticHistory(profile);
        for (int i = 0; i < 220; i++) history.Add(DiagnosticCategory.Recovery, DiagnosticOutcome.Completed);
        check("Diagnostic retention bounded", history.Read().Count == DiagnosticHistory.Limit);
        var malicious = new HealthFinding(HealthCheck.Authentication, DiagnosticCategory.Authentication, HealthStatus.NeedsAttention, sentinel + " AB12-CD345");
        string export = history.Export([malicious]);
        check("Sanitized exports exclude arbitrary descriptions and device codes", !export.Contains(sentinel) && !export.Contains("AB12-CD345") && !export.Contains(root));
        history.Clear(); check("History clear preserves settings", history.Read().Count == 0 && File.Exists(store.FilePath));
        var startup = new StartupHealth(profile); check("First startup clean", !startup.Begin()); check("Interrupted startup detected", startup.Begin()); startup.Complete(); check("Clean shutdown clears marker", !startup.Begin()); startup.Complete();
        var v = new Vault(Path.Combine(root, "backup-vault")); var id = Guid.NewGuid(); v.Save(new(id, "Synthetic service", "fixture", CredentialKind.ServiceConfiguration, sentinel));
        string vbackup = Path.Combine(root, "synthetic-vault.dpapi");
        rejected = false; try { v.Backup(vbackup, false); } catch (InvalidOperationException) { rejected = true; }
        check("Vault backup requires explicit approval", rejected && !File.Exists(vbackup));
        v.Backup(vbackup, true); v.Delete(id); v.Restore(vbackup, true);
        check("Encrypted vault backup and restore", v.Reveal(id) == sentinel &&
            Directory.EnumerateFiles(Path.GetDirectoryName(v.FilePath)!,"vault.dpapi.before-restore-*").Count()==1);
        File.WriteAllBytes(vbackup,Dpapi.Protect("[{}]"u8.ToArray()));
        rejected=false;
        try{v.Restore(vbackup,true);}catch(System.Security.Cryptography.CryptographicException){rejected=true;}
        check("Unrelated DPAPI documents cannot replace a live vault",rejected && v.Reveal(id)==sentinel);
        var acl=new DirectoryInfo(Path.GetDirectoryName(v.FilePath)!).GetAccessControl();
        check("New vault directory has a private Windows ACL",acl.AreAccessRulesProtected &&
            acl.GetAccessRules(true,true,typeof(System.Security.Principal.SecurityIdentifier))
                .Cast<System.Security.AccessControl.FileSystemAccessRule>().All(rule=>rule.IdentityReference.Equals(System.Security.Principal.WindowsIdentity.GetCurrent().User)));
        settings.Model = "x'; Write-Output bad"; rejected = false; try { AdaptiveTests.Terminal(settings, false); } catch (InvalidOperationException) { rejected = true; }
        check("Terminal arguments reject shell injection", rejected);
        settings.Model = ""; settings.CodexProfile = "fixture-profile"; settings.NoAlternateScreen = true;
        check("Terminal configuration uses explicit CLI arguments", AdaptiveTests.Terminal(settings, false).ArgumentList.Last().Contains("'--no-alt-screen'") && AdaptiveTests.Terminal(settings, false).ArgumentList.Last().Contains("'fixture-profile'"));
        var guardian = new GuardianEngine(); var firstCheck = guardian.Check(settings, profile, false); rejected = false;
        try { await guardian.Check(settings, profile, false); } catch (InvalidOperationException) { rejected = true; }
        check("Guardian prevents overlapping checks", rejected); var report = await firstCheck;
        check("Real bounded Guardian executes synthetic CLI without inventing auth", report.Authentication == AuthState.Unauthenticated && report.Findings.Any(f => f.Check == HealthCheck.CodexExecutable && f.Status == HealthStatus.Ready));
        check("Guardian releases check gate", !guardian.IsRunning);
    }
}
