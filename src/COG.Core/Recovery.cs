using System.Text.Json;

namespace Cog;

public enum RecoveryRecipe { CodexPath, PowerShellSelection, CommandWrapper, CodexLogin, BrowserPath, GithubLogin, CodexConflict, ConfigurationAccess, DamagedSettings, Startup, WorkspacePermissions }
public sealed class RecoveryPlan
{
    public RecoveryRecipe Recipe { get; }
    public string Explanation { get; }
    public string Preview { get; }
    public string ExpectedFingerprint { get; }
    internal (ToolId Id,string Path,string Digest)[] Reviews {get;init;}=[];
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
    (ToolId Id,string Path,string Digest)[] Reviews(RecoveryRecipe recipe,Settings candidate)
    {
        var result=new List<(ToolId,string,string)>();
        InstallIndex? approvals=null;
        void Check(ToolId id,string path)
        {
            if(!Discovery.ValidFile(path))return;
            try{approvals??=new InstallStore(root).Load();}catch{approvals=new();}
            if(LauncherIdentity.CanProbe(id,path,approvals))return;
            var digest=LauncherIdentity.Digest(path);
            // Validate eligibility against an in-memory copy first. A damaged
            // managed package cannot be promoted by a manual file review.
            LauncherIdentity.ReviewFile(approvals,id,path,digest,false);
            result.Add((id,path,digest));
        }
        bool codex=recipe is RecoveryRecipe.CodexPath or RecoveryRecipe.CommandWrapper or RecoveryRecipe.CodexConflict
            or RecoveryRecipe.DamagedSettings or RecoveryRecipe.Startup or RecoveryRecipe.WorkspacePermissions;
        if(recipe is RecoveryRecipe.PowerShellSelection or RecoveryRecipe.DamagedSettings or RecoveryRecipe.Startup or RecoveryRecipe.WorkspacePermissions ||
            codex && candidate.CodexPath.EndsWith(".ps1",StringComparison.OrdinalIgnoreCase))
            Check(ToolId.PowerShell,candidate.PowerShellPath);
        if(codex)Check(ToolId.Codex,candidate.CodexPath);
        return [..result];
    }
    public static string Describe(RecoveryRecipe recipe) => recipe switch
    {
        RecoveryRecipe.CodexPath => "Use a verified absolute Codex path in COG. This repairs COG's ability to launch Codex without changing your system PATH.",
        RecoveryRecipe.PowerShellSelection => "Verify and select PowerShell 7 or later for COG.",
        RecoveryRecipe.CommandWrapper => "Verify a public Codex launcher or standalone executable. Existing wrappers remain intact.",
        RecoveryRecipe.CodexLogin => "Request an official device code for the selected Codex home. Authorize in a browser on any device. COG cannot undo authentication changes.",
        RecoveryRecipe.BrowserPath => "Save the selected browser after checking its product information.",
        RecoveryRecipe.GithubLogin => "Run GitHub CLI browser login in a visible terminal. Verify the account afterward. COG cannot undo authentication changes.",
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
        if (recipe == RecoveryRecipe.WorkspacePermissions)
        {
            var shell=WorkspacePermissions.ProbeShell(candidate);
            command+="\nPer-command override   --config windows.sandbox=mxc\nNormal terminal   --sandbox workspace-write --ask-for-approval on-request\nVerification   codex --config windows.sandbox=mxc sandbox --include-managed-config --permission-profile :workspace --cd <disposable folder> -- "+
                Processes.QuotePs(shell)+" -NoProfile -Command <write one fixed fixture file>\nNo elevation, global configuration write or unrestricted fallback.";
            if(shell!=candidate.PowerShellPath)command+="\nThis probe uses Windows PowerShell because the sandbox needs an unpackaged test program. Your selected terminal stays unchanged.";
        }
        var reviews=Reviews(recipe,candidate);
        if(reviews.Length>0)command+="\n\nCOG cannot confirm the source of the following files. Approving this plan allows them to run now and during future checks. Continue only if you trust these exact files."+
            string.Concat(reviews.Select(entry=>"\n"+entry.Id+"   "+entry.Path+"\nSHA-256   "+entry.Digest));
        return new(recipe, Describe(recipe), command, store.Fingerprint, candidate){Reviews=reviews};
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
            var reviewed=plan.Reviews;
            if(!reviewed.SequenceEqual(Reviews(plan.Recipe,candidate)))
                return new(false,false,"The selected programs changed after the preview. Review a new plan.");
            if (!await VerifySelection(plan.Recipe, candidate, token)) return new(false, false, "The proposed selection did not pass its checks. Existing settings were preserved.");
            if (plan.Recipe == RecoveryRecipe.ConfigurationAccess && !Directory.Exists(candidate.CodexHome)) { Directory.CreateDirectory(candidate.CodexHome); createdHome = true; }
            backup = store.Save(candidate,plan.ExpectedFingerprint); changedFingerprint = store.Fingerprint;
            var saved = store.Load();
            if (JsonSerializer.Serialize(saved) != JsonSerializer.Serialize(candidate) ||
                !reviewed.SequenceEqual(Reviews(plan.Recipe,saved)) || !await VerifySelection(plan.Recipe, saved, token))throw new InvalidOperationException();
            if(reviewed.Length>0)new InstallStore(root).Change(index=>
            {
                foreach(var entry in reviewed)LauncherIdentity.ReviewFile(index,entry.Id,entry.Path,entry.Digest,false);
            });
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
        if (recipe == RecoveryRecipe.BrowserPath) return Browser.Supported(s.BrowserPath);
        if (recipe == RecoveryRecipe.ConfigurationAccess)
        {
            if (!Directory.Exists(s.CodexHome)) return Directory.Exists(Path.GetDirectoryName(s.CodexHome));
            using var entries = Directory.EnumerateFileSystemEntries(s.CodexHome).GetEnumerator(); _ = entries.MoveNext(); return true;
        }
        if (recipe == RecoveryRecipe.PowerShellSelection) return (await Discovery.ProbeShell(s.PowerShellPath,token)).Major>=7;
        if (recipe is RecoveryRecipe.DamagedSettings or RecoveryRecipe.Startup)
        {
            if (s.PowerShellPath.Length>0 && (await Discovery.ProbeShell(s.PowerShellPath,token)).Major<7) return false;
            if (s.BrowserPath.Length>0 && !Browser.Supported(s.BrowserPath)) return false;
            if (s.CodexPath.Length==0) return true;
        }
        return Discovery.Classify(s.CodexPath,"Settings") is {} candidate &&
            (await Discovery.Verify(candidate,s,token)).Install.Eligible;
    }
}

public sealed class StartupHealth(string root)
{
    private string Marker => Path.Combine(root, "session.running");
    public bool Begin() { bool interrupted = File.Exists(Marker); LocalData.SecureDirectory(root); LocalData.AtomicWrite(Marker, "COG session active"u8.ToArray()); return interrupted; }
    public void Complete() { if (File.Exists(Marker)) File.Delete(Marker); }
}
