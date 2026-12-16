using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Cog;

public enum HealthStatus { Ready, NeedsAttention, NotChecked, Changed }
public enum HealthCheck { CodexExecutable, CodexPath, CodexVersions, PowerShellExecutable, BrowserExecutable, Authentication, GithubAuthentication, GitConfiguration, HomeAccess, Settings, VaultAccess, Memory, Disk, Runtime, Components, Startup, InstallationState, WorkspacePermissions, ConfigurationChanged }
public sealed record HealthFinding(HealthCheck Check, DiagnosticCategory Category, HealthStatus Status, string Explanation, RecoveryRecipe? Recovery = null)
{
    public string Label => Status switch {HealthStatus.NeedsAttention=>"Needs attention",HealthStatus.NotChecked=>"Not checked",_=>Status.ToString()};
    public override string ToString() => $"{Category}: {Status} — {Explanation}";
}
public sealed class HealthSnapshot
{
    public bool CodexAvailable { get; set; }
    public bool CodexOnPath { get; set; }
    public bool CodexVersionValid { get; set; }
    public int CodexInstallations { get; set; }
    public bool PowerShellValid { get; set; }
    public bool BrowserValid { get; set; }
    public AuthState Authentication { get; set; } = AuthState.Error;
    public bool GithubAuthenticated { get; set; }
    public bool GitConfigured { get; set; }
    public bool HomeAccessible { get; set; }
    public bool SettingsValid { get; set; }
    public bool VaultAccessible { get; set; }
    public ulong AvailableMemory { get; set; }
    public long FreeDisk { get; set; }
    public bool ComponentsPresent { get; set; }
    public bool PreviousStartupFailed { get; set; }
    public bool InstallationConflict { get; set; }
    public WorkspacePermission WorkspacePermission { get; set; }
    public ConfigurationObservation Configuration { get; set; } = new(ConfigurationChangeState.Baseline, []);
}
public sealed record GuardianReport(DateTimeOffset CheckedAt, IReadOnlyList<HealthFinding> Findings, string TechnicalDetails, AuthState Authentication);

public sealed class GuardianEngine
{
    private int running;
    private readonly ConfigurationChangeTracker configuration = new();
    public bool IsRunning => Volatile.Read(ref running) != 0;
    public static IReadOnlyList<HealthFinding> Diagnose(HealthSnapshot s)
    {
        var list = new List<HealthFinding>();
        void Add(HealthCheck check, DiagnosticCategory category, bool ready, string good, string bad, RecoveryRecipe? recipe = null) =>
            list.Add(new(check, category, ready ? HealthStatus.Ready : HealthStatus.NeedsAttention, ready ? good : bad, ready ? null : recipe));
        Add(HealthCheck.CodexExecutable, DiagnosticCategory.Codex, s.CodexAvailable && s.CodexVersionValid, "Codex is ready to open.", "Codex could not start with the selected path. Review the executable selection.", RecoveryRecipe.CommandWrapper);
        Add(HealthCheck.CodexPath, DiagnosticCategory.Codex, s.CodexOnPath, "Codex is available on PATH.", "Your terminal cannot find Codex on PATH. COG can use a verified absolute path.", RecoveryRecipe.CodexPath);
        Add(HealthCheck.CodexVersions, DiagnosticCategory.Codex, s.CodexInstallations <= 1, "No conflicting Codex installations were detected.", "Multiple Codex entries were found. Choose the version COG should use; wrappers may refer to the same installation.", RecoveryRecipe.CodexConflict);
        Add(HealthCheck.PowerShellExecutable, DiagnosticCategory.PowerShell, s.PowerShellValid, "PowerShell 7 or later is ready.", "Select a working PowerShell 7 or later executable.", RecoveryRecipe.PowerShellSelection);
        Add(HealthCheck.BrowserExecutable, DiagnosticCategory.Browser, s.BrowserValid, "Configured browser is available. Opening the authorization page is a separate interactive check.", "A browser is optional. Select a supported browser for device sign-in or authorize elsewhere.", RecoveryRecipe.BrowserPath);
        Add(HealthCheck.Authentication, DiagnosticCategory.Authentication, s.Authentication is AuthState.ChatGpt or AuthState.ApiKey, s.Authentication==AuthState.ApiKey ? "An API key is active in Codex." : "ChatGPT is connected in the selected Codex home.", s.Authentication == AuthState.Unauthenticated ? "Your Codex session is not connected to ChatGPT. Click Login to reconnect." : "ChatGPT connection could not be confirmed. Inspect the selected home and try official login.", RecoveryRecipe.CodexLogin);
        Add(HealthCheck.GithubAuthentication, DiagnosticCategory.Github, s.GithubAuthenticated, "Git and GitHub CLI are available; the active GitHub account is connected.", "GitHub CLI is unavailable or needs login. You can still use local Codex.", RecoveryRecipe.GithubLogin);
        Add(HealthCheck.GitConfiguration, DiagnosticCategory.Github, s.GitConfigured, "Git author name and email are configured for this project.", "Git author identity is not configured. Configure it before committing source code.");
        Add(HealthCheck.HomeAccess, DiagnosticCategory.Settings, s.HomeAccessible, "The selected Codex home can be read.", "The selected Codex home is missing or inaccessible. Choose or create your own configuration folder.", RecoveryRecipe.ConfigurationAccess);
        Add(HealthCheck.Settings, DiagnosticCategory.Settings, s.SettingsValid, "COG settings are readable.", "COG settings need repair. Original settings will be backed up before any change.", RecoveryRecipe.DamagedSettings);
        Add(HealthCheck.VaultAccess, DiagnosticCategory.Vault, s.VaultAccessible, "Vault file access is available. Secrets remain protected with current-user Windows encryption.", "The vault is inaccessible. Use the Windows account that created it; COG will preserve the file.");
        Add(HealthCheck.Memory, DiagnosticCategory.System, s.AvailableMemory >= 512UL * 1024 * 1024, "Available memory is above the 512 MB warning threshold.", "Available memory is low. Close applications you no longer need.");
        Add(HealthCheck.Disk, DiagnosticCategory.System, s.FreeDisk >= 512L * 1024 * 1024, "Available disk space is above the 512 MB warning threshold.", "Available disk space is low or unavailable. Choose a drive with free space before a large task.");
        Add(HealthCheck.Components, DiagnosticCategory.Application, s.ComponentsPresent, "Application components are present.", "Application components are missing. Use a verified COG installer after preserving your data.");
        Add(HealthCheck.Startup, DiagnosticCategory.Application, !s.PreviousStartupFailed, "The previous application session closed cleanly.", "The previous session ended unexpectedly. Review settings and diagnostics before clearing this notice.", RecoveryRecipe.Startup);
        Add(HealthCheck.InstallationState, DiagnosticCategory.Application, !s.InstallationConflict, "COG's registered installation has no missing executable conflict.", "COG's registered installation points to a missing executable. Review the verified installer and preserve your data.", RecoveryRecipe.Startup);
        list.Add(new(HealthCheck.WorkspacePermissions, DiagnosticCategory.Codex,
            s.WorkspacePermission == WorkspacePermission.WorkspaceWrite ? HealthStatus.Ready : s.WorkspacePermission == WorkspacePermission.Unknown ? HealthStatus.NotChecked : HealthStatus.NeedsAttention,
            s.WorkspacePermission switch
            {
                WorkspacePermission.WorkspaceWrite => "The official Codex debug context recognizes workspace-write. Task success still requires checking its output files.",
                WorkspacePermission.ReadOnly => "Codex reports read-only even when COG requests workspace-write. Login can work while file editing fails. Review the Windows sandbox backend and managed permissions. Recovery can verify MXC on compatible devices without changing global Codex settings.",
                WorkspacePermission.FullAccess => "The official context reports broader access than the requested workspace mode. Inspect managed permissions before running a task; COG will not silently widen access.",
                _ => "Workspace permissions have not been verified. Inspect /status inside the official terminal."
            }, s.WorkspacePermission == WorkspacePermission.ReadOnly ? RecoveryRecipe.WorkspacePermissions : null));
        list.Add(new(HealthCheck.Runtime, DiagnosticCategory.System, Environment.Version.Major >= 10 ? HealthStatus.Ready : HealthStatus.NeedsAttention, "Running .NET " + Environment.Version));
        list.Add(new(HealthCheck.ConfigurationChanged, DiagnosticCategory.Settings,
            s.Configuration.State == ConfigurationChangeState.Changed ? HealthStatus.Changed : s.Configuration.State == ConfigurationChangeState.Unavailable ? HealthStatus.NotChecked : HealthStatus.Ready,
            s.Configuration.Explain()));
        return list;
    }
    public async Task<GuardianReport> Check(Settings selected, string root, bool previousStartupFailed, CancellationToken token = default, CapabilitySet? capabilities=null, GithubStatus? githubStatus=null, WorkspacePermission observedPermission=WorkspacePermission.Unknown)
    {
        if (Interlocked.CompareExchange(ref running, 1, 0) != 0) throw new InvalidOperationException("A health check is already running.");
        try
        {
            var settings = selected.Snapshot();
            var s = new HealthSnapshot { PreviousStartupFailed = previousStartupFailed };
            s.Configuration = configuration.Observe(settings.CodexHome);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromSeconds(45));
            InstallIndex? approvals;
            try{approvals=new InstallStore(root).Load();}catch{approvals=new();}
            if(!LauncherIdentity.CanProbe(ToolId.PowerShell,settings.PowerShellPath,approvals))settings.PowerShellPath="";
            var shell = await Discovery.ProbeShell(settings.PowerShellPath,deadline.Token);
            s.PowerShellValid=shell.Major>=7;
            s.CodexAvailable=LauncherIdentity.CanProbe(ToolId.Codex,settings.CodexPath,approvals);
            var codex=s.CodexAvailable ? await Processes.Run(Processes.Codex(Discovery.ProbeSettings(settings,settings.CodexPath),false,"--version"),5,deadline.Token) : new CommandResult(-1,"");
            s.CodexVersionValid=CapabilityEngine.VersionOf(codex)!=null;
            var paths=Discovery.OnPath("codex.exe").Concat(Discovery.OnPath("codex.cmd")).Concat(Discovery.OnPath("codex.ps1")).ToArray();
            s.CodexOnPath=paths.Length>0;
            s.CodexInstallations=paths.Append(settings.CodexPath).Where(Discovery.ValidFile)
                .Select(p=>Discovery.Classify(p,"Guardian") is { Package.Length: >0 } item ? item.Package : p)
                .Distinct(Discovery.Paths).Count();
            s.BrowserValid=Browser.Supported(settings.BrowserPath);
            if(s.CodexVersionValid && (capabilities==null || capabilities.Has("login status")))
                s.Authentication=AuthStatus.Parse(await Processes.Run(Processes.Codex(Discovery.ProbeSettings(settings,settings.CodexPath),false,"login","status"),8,deadline.Token)).State;
            s.WorkspacePermission=observedPermission;
            var github=githubStatus??new GithubStatus("Not checked","Not checked","Not checked",false);
            s.GithubAuthenticated=github.Authenticated && github.GitVersion!="Missing";
            string git = LauncherIdentity.Known(ToolId.Git) ?? "";
            if (git.Length > 0 && Directory.Exists(settings.WorkingDirectory))
            {
                async Task<bool> Configured(string key)
                {
                    var info = Processes.StartInfo(git, "config", "--get", key); info.WorkingDirectory = settings.WorkingDirectory;
                    var result = await Processes.Run(info, 3, deadline.Token); return result.ExitCode == 0 && result.Output.Trim().Length > 0;
                }
                s.GitConfigured = await Configured("user.name") && await Configured("user.email");
            }
            s.HomeAccessible = AccessibleDirectory(settings.CodexHome);
            try { _ = new SettingsStore(root).Load(); s.SettingsValid = true; } catch { }
            try { var file = Path.Combine(root, "vault.dpapi"); if (File.Exists(file)) { using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read); } s.VaultAccessible = true; } catch { }
            s.AvailableMemory = AvailableMemory();
            try { s.FreeDisk = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(settings.WorkingDirectory))!).AvailableFreeSpace; } catch { }
            s.ComponentsPresent = typeof(Discovery).Assembly.GetName().Name=="COG.Core" && File.Exists(Environment.ProcessPath);
            using (var installed = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{7753BE22-A4DA-4C3F-A471-2D6DC2B984F3}_is1"))
                s.InstallationConflict = installed?.GetValue("InstallLocation") is string installedPath && !File.Exists(Path.Combine(installedPath, "COG.exe"));
            string store = CredentialStore(settings.CodexHome);
            string details = $"Codex {Discovery.ParseVersion(codex.Output)}: {settings.CodexPath}\nPowerShell {shell.Version}: {settings.PowerShellPath}\nActive CODEX_HOME: {settings.CodexHome}\nCredential-store setting: {store}\nGit {github.GitVersion}; gh {github.GhVersion}; active account: {github.Account}\nWorking directory: {settings.WorkingDirectory}\n.NET {Environment.Version}; {RuntimeInformation.OSDescription}; {RuntimeInformation.ProcessArchitecture}\nAvailable RAM: {s.AvailableMemory / 1024 / 1024} MB; disk: {s.FreeDisk / 1024 / 1024} MB\nManaged check: completed; COG process: {Environment.ProcessId}\n";
            foreach (string name in new[] { "CODEX_HOME", "OPENAI_API_KEY", "CODEX_API_KEY", "CODEX_ACCESS_TOKEN", "GH_TOKEN", "GITHUB_TOKEN" }) details += name + ": " + (Environment.GetEnvironmentVariable(name) is null ? "not set" : "set (value withheld)") + "\n";
            details += "Requested sandbox: workspace-write; debug context: " + s.WorkspacePermission + "\nWindows backend: " + (settings.UseMxcSandbox ? "MXC (COG per-command override)" : "Codex's existing selection; no override") + "\n";
            var findings=Diagnose(s).ToList();
            if(githubStatus==null) findings[findings.FindIndex(f=>f.Check==HealthCheck.GithubAuthentication)]=new(HealthCheck.GithubAuthentication,DiagnosticCategory.Github,HealthStatus.NotChecked,"Open GitHub to verify the active account.");
            if(capabilities!=null && !capabilities.Has("login status")) findings[findings.FindIndex(f=>f.Check==HealthCheck.Authentication)]=new(HealthCheck.Authentication,DiagnosticCategory.Authentication,HealthStatus.NotChecked,"The selected CLI has no verified login status interface.");
            return new(DateTimeOffset.UtcNow,findings,details,s.Authentication);
        }
        finally { Interlocked.Exchange(ref running, 0); }
    }
    private static bool AccessibleDirectory(string path) { try { if (!Directory.Exists(path)) return false; using var entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator(); _ = entries.MoveNext(); return true; } catch { return false; } }
    public static string CredentialStore(string home)
    {
        try
        {
            var file = Path.Combine(home, "config.toml");
            if (!File.Exists(file) || new FileInfo(file).Length > 256_000) return "default / not overridden in config.toml";
            // Only the top-level allowlisted selector is interpreted. Never read auth.json or vault contents.
            foreach (var line in File.ReadLines(file))
            {
                if (line.TrimStart().StartsWith('[')) break;
                var match = Regex.Match(line, "^\\s*cli_auth_credentials_store\\s*=\\s*[\"'](file|keyring|auto|ephemeral)[\"']\\s*(?:#.*)?$");
                if (match.Success) return match.Groups[1].Value + " (config.toml; CLI policy may override)";
            }
        }
        catch { return "unavailable"; }
        return "default / not overridden in config.toml";
    }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryStatus { public uint Length, Load; public ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended; }
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    private static ulong AvailableMemory() { var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() }; return GlobalMemoryStatusEx(ref status) ? status.AvailablePhysical : 0; }
}

