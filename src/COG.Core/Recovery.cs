using System.Text.Json;

namespace Cog;

public enum RecoveryRecipe { CodexPath, PowerShellSelection, CommandWrapper, CodexLogin, BrowserPath, GithubLogin, CodexConflict, ConfigurationAccess, DamagedSettings, Startup, WorkspacePermissions }
public sealed class RecoveryPlan
{
    public RecoveryRecipe Recipe { get; }
    public string Explanation { get; }
    public string Preview { get; }
    public string ExpectedFingerprint { get; }
    private readonly string settingsJson;
    public Settings Candidate => JsonSerializer.Deserialize<Settings>(settingsJson)!;
    public bool Interactive => Recipe is RecoveryRecipe.CodexLogin or RecoveryRecipe.GithubLogin;
    internal RecoveryPlan(RecoveryRecipe recipe, string explanation, string preview, string fingerprint, Settings candidate)
    { Recipe = recipe; Explanation = explanation; Preview = preview; ExpectedFingerprint = fingerprint; settingsJson = JsonSerializer.Serialize(candidate); }
}
public sealed record RecoveryResult(bool Recovered, bool RolledBack, string Explanation);
public sealed class RecoveryEngine(string root)
{
    private readonly SettingsStore store = new(root);
    private int active;
    public static string Describe(RecoveryRecipe recipe) => recipe switch
    {
        RecoveryRecipe.CodexPath => "Use a verified absolute Codex path in COG. This repairs COG's ability to launch Codex without changing your system PATH.",
        RecoveryRecipe.PowerShellSelection => "Select a verified PowerShell 7.7+ executable for COG.",
        RecoveryRecipe.CommandWrapper => "Bypass a missing or outdated wrapper by selecting the verified native Codex executable. Installed wrappers remain intact.",
        RecoveryRecipe.CodexLogin => "Open official visual device login. You authorize access in Ungoogled Chromium. COG verifies the same Codex home afterward. Authentication cannot be rolled back by COG.",
        RecoveryRecipe.BrowserPath => "Save your selected Chromium path after verifying the executable and your Ungoogled Chromium confirmation.",
        RecoveryRecipe.GithubLogin => "Run official GitHub CLI browser login in a visible PowerShell terminal using your selected Chromium. Verify the active account afterward. Authentication cannot be rolled back by COG.",
        RecoveryRecipe.CodexConflict => "Choose one verified Codex executable for COG. Other installed versions remain available.",
        RecoveryRecipe.ConfigurationAccess => "Select an accessible Codex home, or create the selected missing folder. Existing authentication files will not be copied or changed.",
        RecoveryRecipe.DamagedSettings => "Save validated COG settings. The previous file, including malformed content, is backed up with current-user encryption before replacement.",
        RecoveryRecipe.Startup => "Validate and save COG settings, then acknowledge the interrupted startup. Missing application binaries require the verified installer; packages are not reinstalled automatically.",
        RecoveryRecipe.WorkspacePermissions => "Verify Windows and Codex workspace writes in a disposable subfolder, then enable the supported MXC sandbox for COG launches. This adds a per-command windows.sandbox=mxc override while keeping workspace-write and approvals. Codex configuration, credentials and Windows setup are unchanged. Unsupported devices fail verification without saving this choice.",
        _ => throw new ArgumentOutOfRangeException(nameof(recipe))
    };
    public RecoveryPlan Prepare(RecoveryRecipe recipe, Settings candidate)
    {
        candidate.Validate();
        string command = recipe switch
        {
            RecoveryRecipe.CodexLogin => $"{candidate.CodexPath} login --device-auth\nCODEX_HOME={candidate.CodexHome}",
            RecoveryRecipe.GithubLogin => "gh auth login --hostname github.com --web\nGH_BROWSER=" + candidate.BrowserPath,
            _ => "Encrypted backup of COG settings, then atomic write:\n" + store.FilePath + "\nCodex: " + candidate.CodexPath + "\nPowerShell: " + candidate.PowerShellPath + "\nBrowser: " + candidate.BrowserPath + "\nCODEX_HOME: " + candidate.CodexHome
        };
        if (recipe == RecoveryRecipe.ConfigurationAccess) command += "\nCreate directory only if missing: " + candidate.CodexHome;
        if (recipe == RecoveryRecipe.WorkspacePermissions) command += "\nPer-command override: -c windows.sandbox=\"mxc\"\nNormal terminal: --sandbox workspace-write --ask-for-approval on-request\nVerification: codex sandbox --include-managed-config --permission-profile :workspace -C <disposable folder> -- <PowerShell> -NoProfile -Command <write one fixed fixture file>\nNo elevation, global configuration write or unrestricted fallback.";
        return new(recipe, Describe(recipe), command, store.Fingerprint, candidate);
    }
    public async Task<RecoveryResult> Execute(RecoveryPlan plan, bool authorized, CancellationToken token = default)
    {
        if (!authorized) return new(false, false, "No changes made: approval was not given.");
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0) return new(false, false, "Another recovery is running.");
        string? backup = null; string? changedFingerprint = null; bool createdHome = false;
        var candidate = plan.Candidate;
        try
        {
            if (plan.Interactive) return new(false, false, "Use interactive authentication, then Check My Computer.");
            if (plan.ExpectedFingerprint != store.Fingerprint) return new(false, false, "Settings changed after the preview. Review a new plan.");
            if (!await VerifySelection(plan.Recipe, candidate, token)) return new(false, false, "The proposed selection did not pass its checks. Existing settings were preserved.");
            backup = store.Backup();
            if (plan.Recipe == RecoveryRecipe.ConfigurationAccess && !Directory.Exists(candidate.CodexHome)) { Directory.CreateDirectory(candidate.CodexHome); createdHome = true; }
            store.Save(candidate); changedFingerprint = store.Fingerprint;
            var saved = store.Load();
            if (JsonSerializer.Serialize(saved) != JsonSerializer.Serialize(candidate) || !await VerifySelection(plan.Recipe, saved, token)) throw new InvalidOperationException();
            return new(true, false, "Recovered: the saved selection passed verification. An encrypted settings backup is available when a previous file existed.");
        }
        catch
        {
            bool rolledBack = false;
            try
            {
                if (changedFingerprint is not null && store.Fingerprint == changedFingerprint)
                {
                    if (backup is not null) store.Restore(backup, true, changedFingerprint, validate: false);
                    else File.Delete(store.FilePath);
                    rolledBack = true;
                }
                if (createdHome && Directory.Exists(candidate.CodexHome) && !Directory.EnumerateFileSystemEntries(candidate.CodexHome).Any()) Directory.Delete(candidate.CodexHome);
            }
            catch { rolledBack = false; }
            return new(false, rolledBack, rolledBack ? "Verification failed. Previous settings were restored." : "Recovery did not complete. Inspect settings and encrypted backups; no authentication files were replaced.");
        }
        finally { Interlocked.Exchange(ref active, 0); }
    }
    private static async Task<bool> VerifySelection(RecoveryRecipe recipe, Settings s, CancellationToken token)
    {
        s.Validate(); token.ThrowIfCancellationRequested();
        if (recipe == RecoveryRecipe.WorkspacePermissions) return await Cog.WorkspacePermissions.VerifyMxc(s, token) == WorkspaceProbeOutcome.Verified && await Cog.WorkspacePermissions.Inspect(s, token) == WorkspacePermission.WorkspaceWrite;
        if (recipe == RecoveryRecipe.BrowserPath) return Browser.IsChromium(s.BrowserPath) && s.UngoogledConfirmed;
        if (recipe == RecoveryRecipe.ConfigurationAccess)
        {
            if (!Directory.Exists(s.CodexHome)) return Directory.Exists(Path.GetDirectoryName(s.CodexHome));
            using var entries = Directory.EnumerateFileSystemEntries(s.CodexHome).GetEnumerator(); _ = entries.MoveNext(); return true;
        }
        if (!File.Exists(s.PowerShellPath)) return false;
        var shell = await Processes.Run(Processes.StartInfo(s.PowerShellPath, "-NoProfile", "-Command", "$PSVersionTable.PSVersion.ToString()"), 5, token);
        if (shell.ExitCode != 0 || Discovery.ParseVersion(shell.Output) < new Version(7, 7)) return false;
        if (recipe == RecoveryRecipe.PowerShellSelection) return true;
        if (!File.Exists(s.CodexPath)) return false;
        var codex = await Processes.Run(Processes.Codex(s, false, "--version"), 5, token);
        return codex.ExitCode == 0 && System.Text.RegularExpressions.Regex.IsMatch(codex.Output, @"\bcodex-cli \d+\.\d+\.\d+");
    }
}

public sealed class StartupHealth(string root)
{
    private string Marker => Path.Combine(root, "session.running");
    public bool Begin() { bool interrupted = File.Exists(Marker); LocalData.SecureDirectory(root); LocalData.AtomicWrite(Marker, "COG session active"u8.ToArray()); return interrupted; }
    public void Complete() { if (File.Exists(Marker)) File.Delete(Marker); }
}
