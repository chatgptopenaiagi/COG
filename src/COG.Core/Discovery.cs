using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Cog;

public enum Distribution { Unknown, Npm, Standalone, WindowsPackage, Native, PowerShellScript, CommandScript, WindowsPowerShell, PowerShell }
public sealed record Installation(string Path, string Version, bool Eligible, string Source = "Manual",
    Distribution Channel = Distribution.Unknown, string Detail = "", string Package = "", string Alias = "")
{
    public override string ToString() => $"{(Eligible ? Version : "Unverified")}  ·  {Channel}  ·  {Source}  ·  {Path}  {Detail}";
}
public sealed record Candidate(string Path, string Source, Distribution Channel, string Package = "", string Alias = "");

public static class Discovery
{
    internal static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static string User => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static string Programs => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    static string Store => Path.Combine(Local,"Microsoft","WindowsApps");
    static string Standalone => Path.Combine(Local,"Programs","OpenAI","Codex","bin");

    public static IEnumerable<string> OnPath(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';',StringSplitOptions.RemoveEmptyEntries))
        {
            string path;
            try
            {
                string baseDir = dir.Trim().Trim('"');
                if (!DevelopmentSources.LocalPath(baseDir)) continue; // Never search a relative or network path.
                path = Path.GetFullPath(Path.Combine(baseDir,name));
            }
            catch { continue; }
            if (File.Exists(path)) yield return path;
        }
    }
    static string[] Children(string root, string filter = "*")
    {
        try { return Directory.EnumerateDirectories(root,filter).Take(32).ToArray(); }
        catch { return []; }
    }
    public static Version ParseVersion(string text)
    {
        var match = Regex.Match(text, @"\d+\.\d+(?:\.\d+)?");
        return Version.TryParse(match.Value, out var v) ? v : new(0,0);
    }
    public static string? NodePath() => LauncherIdentity.Known(ToolId.Node);
    public static string? NpmPath() => LauncherIdentity.Known(ToolId.Npm);
    public static string? TerminalPath() => OnPath("wt.exe").Prepend(Path.Combine(Store,"wt.exe")).FirstOrDefault(LauncherIdentity.IsTerminal);
    public static InstrumentRow[] SystemTools(IEnumerable<string> packages,string? wt)
    {
        var rows=new List<InstrumentRow>();
        var cmd=Processes.CommandPrompt;
        if(File.Exists(cmd))rows.Add(new("Command Prompt",FileVersionInfo.GetVersionInfo(cmd).ProductVersion??"Windows",cmd,
            InstrumentState.AVAILABLE,"System console",Environment.Is64BitOperatingSystem?"64-bit":"32-bit",
            "Windows command interpreter. Automatic launch does not require Windows Terminal.",DateTimeOffset.UtcNow));
        foreach(var package in packages)
        {
            string[] fields=package.Split('|');
            if(fields.Length!=3 || !Path.IsPathFullyQualified(fields[2]) || !Directory.Exists(fields[2]))continue;
            if(fields[0]=="OpenAI.Codex")
                rows.Add(new("Codex Desktop",fields[1],fields[2],InstrumentState.AVAILABLE,
                    "Windows application package","Windows","Separate application, excluded from CLI launch and update selection.",DateTimeOffset.UtcNow));
            if(fields[0]=="Microsoft.WindowsTerminal")
            {
                string path=Path.Combine(fields[2],"WindowsTerminal.exe");
                rows.Add(new("Windows Terminal",fields[1],path,ValidFile(path)&&wt!=null?InstrumentState.AVAILABLE:InstrumentState.DEGRADED,
                    wt==null?"Check application execution aliases.":(IsAlias(wt)?"Application execution alias   ":"Launch command   ")+wt,
                    "Windows","Launched through wt.exe in a new window.",DateTimeOffset.UtcNow));
            }
        }
        if(wt!=null && !rows.Any(r=>r.Name=="Windows Terminal"))
            rows.Add(new("Windows Terminal","—",wt,InstrumentState.DEGRADED,IsAlias(wt)?"Application execution alias":"Launch command",
                "Windows","Underlying Windows package could not be verified.",DateTimeOffset.UtcNow));
        return [..rows];
    }
    public static bool IsAlias(string path) => path.StartsWith(Store + "\\",StringComparison.OrdinalIgnoreCase);
    public static bool ValidFile(string? path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path);
    public static async Task<string[]> Query(string path, CancellationToken token, params string[] args)
    {
        if (!ValidFile(path)) return [];
        try
        {
            var info = Processes.Tool(path,args);
            info.WorkingDirectory = Environment.SystemDirectory;
            if(Path.GetFileNameWithoutExtension(path).Equals("npm",StringComparison.OrdinalIgnoreCase))
                Processes.PinNode(info,Path.GetDirectoryName(LauncherIdentity.WrapperNode(path))!);
            info.StandardOutputEncoding = System.Text.Encoding.UTF8;
            var result = await Processes.Run(info,5,token);
            token.ThrowIfCancellationRequested();
            return result.ExitCode == 0 ? result.Output.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries) : [];
        }
        catch (OperationCanceledException) { throw; }
        catch { return []; }
    }
    static Task<string[]> CommandSources(string name, CancellationToken token) =>
        Query(Processes.WindowsPowerShell,token,"-NoLogo","-NoProfile","-NonInteractive","-Command",
        "[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false); Get-Command " +
        (name=="pwsh" ? "pwsh" : "codex") + " -All -ErrorAction SilentlyContinue | ForEach-Object { $_.Source }");
    static Task<string[]> Where(string name, CancellationToken token) => Query(Path.Combine(Environment.SystemDirectory,"where.exe"),token,name);
    public static Task<string[]> Packages(CancellationToken token) =>
        Query(Processes.WindowsPowerShell,token,"-NoLogo","-NoProfile","-NonInteractive","-Command",
          "[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false); Get-AppxPackage | Where-Object { $_.Name -in 'Microsoft.PowerShell','Microsoft.WindowsTerminal','OpenAI.Codex','OpenAI.CodexCLI' } | ForEach-Object { $_.Name+'|'+$_.Version+'|'+$_.InstallLocation }");

    public static async Task<List<Installation>> PowerShell(string manual = "", CancellationToken token = default, Task<string[]>? packages = null)
    {
        var locations = new List<(string Path,string Source)>{(manual,"Configured")};
        if(InstallStore.Preferred(ToolId.PowerShell) is {} selected)locations.Add((selected,"Installation Center"));
        if(!LocalData.PrivateTools)
        {
        var sources = CommandSources("pwsh",token);
        var where = Where("pwsh",token);
        packages ??= Packages(token);
        locations.AddRange(OnPath("pwsh.exe").Select(p => (p,"PATH")));
        locations.Add((Path.Combine(Store,"pwsh.exe"),"User application alias"));
        foreach (var baseDir in new[]{ Path.Combine(Programs,"PowerShell"),Path.Combine(Local,"Microsoft","PowerShell") })
            locations.AddRange(Children(baseDir).Select(d => (Path.Combine(d,"pwsh.exe"),"Installation directory")));
        foreach (var row in await packages)
        {
            string[] fields = row.Split('|');
            if (fields.Length==3 && fields[0]=="Microsoft.PowerShell")
                locations.Add((Path.Combine(fields[2],"pwsh.exe"),"Windows package "+fields[1]));
        }
        locations.AddRange((await sources).Select(p => (p,"Get-Command pwsh -All")));
        locations.AddRange((await where).Select(p => (p,"where.exe pwsh")));
        }
        locations.Add((Processes.WindowsPowerShell,"Windows system directory"));
        var result = new List<Installation>();
        foreach (var group in locations.Where(l=>ValidFile(l.Path)).GroupBy(l=>l.Path,Paths).Take(12))
        {
            token.ThrowIfCancellationRequested();
            string source = string.Join(", ",group.Select(l=>l.Source).Distinct());
            if(!LauncherIdentity.CanProbe(ToolId.PowerShell,group.Key))
            {
                result.Add(new(group.Key,"",false,source,Detail:LauncherIdentity.Review));continue;
            }
            var version = await ProbeShell(group.Key,token);
            string actual = version.Actual;
            bool alias = IsAlias(group.Key);
            if (version.Major < 1 || (alias && IsAlias(actual)))
            {
                result.Add(new(group.Key,"unverified",false,source,Detail:"PowerShell did not report its real location.")); continue;
            }
            int existing = result.FindIndex(x => Paths.Equals(x.Path,actual));
            if (existing>=0)
            {
                var old = result[existing];
                result[existing] = old with {Source=old.Source+", "+source, Alias=alias ? group.Key : old.Alias};
                continue;
            }
            if (alias && (!LauncherIdentity.CanProbe(ToolId.PowerShell,actual) || (await ProbeShell(actual,token)).Version != version.Version))
            {
                result.Add(new(group.Key,version.Version,false,source,Detail:"Alias target not executable.")); continue;
            }
            result.Add(new(actual, version.Version,version.Major>=7,source,
                version.Major>=7 ? Distribution.PowerShell : Distribution.WindowsPowerShell,
                version.Major>=7 ? (alias ? "Resolved alias" : "") : "Windows PowerShell fallback",Alias:alias?group.Key:""));
        }
        return result.OrderByDescending(x=>x.Eligible).ThenByDescending(x=>Paths.Equals(x.Path,manual)||Paths.Equals(x.Alias,manual)&&manual.Length>0)
            .ThenByDescending(x=>ParseVersion(x.Version)).ToList();
    }
    public static async Task<(int Major,string Version,string Actual)> ProbeShell(string path,CancellationToken token)
    {
        if (!ValidFile(path) || !new[]{"pwsh.exe","powershell.exe"}.Contains(Path.GetFileName(path), Paths)) return (0,"","");
        var rows = await Query(path,token,"-NoLogo","-NoProfile","-NonInteractive","-Command",
            "[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false); $PSVersionTable.PSVersion.ToString(); [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName");
        if(rows.Length<2 || !ValidFile(rows[1]) || !Regex.IsMatch(rows[0],@"^\d+\.\d+\.\d+[\w.-]*$")) return (0,"","");
        return (ParseVersion(rows[0]).Major,rows[0],rows[1]);
    }

    // Only the package's declared public bin is trusted as a JavaScript entry.
    // Never choose a random vendor binary from an npm cache or staging directory.
    public static (string Version,string Bin)? Package(string manifest)
    {
        try
        {
            if (!File.Exists(manifest) || new FileInfo(manifest).Length>128_000) return null;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(manifest)); var root=doc.RootElement;
            if (root.GetProperty("name").GetString()!="@openai/codex") return null;
            var bin = root.GetProperty("bin");
            string? rel = bin.ValueKind == JsonValueKind.String ? bin.GetString() : bin.GetProperty("codex").GetString();
            if (string.IsNullOrWhiteSpace(rel) || Path.IsPathRooted(rel)) return null;
            string folder = Path.GetFullPath(Path.GetDirectoryName(manifest)!);
            string path = Path.GetFullPath(Path.Combine(folder,rel));
            string version = root.GetProperty("version").GetString() ?? "";
            return path.StartsWith(folder+"\\",StringComparison.OrdinalIgnoreCase) && File.Exists(path) &&
                Regex.IsMatch(version,@"^\d+\.\d+\.\d+[\w.+-]*$") ? (version,path) : null;
        }
        catch { return null; }
    }
    public static string? BinManifest(string path)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(path)!);
        for(int i=0; i<5 && dir!=null; i++,dir=dir.Parent)
        {
            string manifest=Path.Combine(dir.FullName,"package.json");
            if (Package(manifest) is {} package && Paths.Equals(package.Bin,path)) return manifest;
        }
        return null;
    }
    public static bool IsPublicBin(string path) => BinManifest(path) != null;
    public static Candidate? Classify(string path,string source)
    {
        if (!ValidFile(path)) return null;
        string folder=Path.GetDirectoryName(path)!;
        string ext=Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".js" or ".mjs" or ".cjs") return BinManifest(path) is {} manifest ? new(path,source,Distribution.Npm,manifest) : null;
        if (ext is ".ps1" or ".cmd" or ".bat")
        {
            string npm=Path.Combine(folder,"node_modules","@openai","codex","package.json");
            if (Paths.Equals(Path.GetFileNameWithoutExtension(path),"codex") && Package(npm)!=null) return new(path,source,Distribution.Npm,npm);
            return new(path,source,ext==".ps1" ? Distribution.PowerShellScript : Distribution.CommandScript);
        }
        if (ext!=".exe") return null;
        if (IsAlias(path) || folder.Contains(@"\WindowsApps\",StringComparison.OrdinalIgnoreCase)) return new(path,source,Distribution.WindowsPackage,Alias:IsAlias(path)?path:"");
        bool standalone=Paths.Equals(folder,Standalone)||Paths.Equals(folder,Environment.GetEnvironmentVariable("CODEX_INSTALL_DIR"));
        return new(path,source,standalone?Distribution.Standalone:Distribution.Native);
    }

    public static IEnumerable<Candidate> QuickCandidates(string manual = "",string? home=null)
    {
        if (Classify(manual, "Configured") is {} selected) yield return selected;
        if (InstallStore.Preferred(ToolId.Codex) is {} pathInCog && Classify(pathInCog,"Installation Center") is {} active)
            yield return active;
        if(LocalData.PrivateTools)yield break;
        string[] entries = ["codex.exe","codex.cmd","codex.ps1","codex.bat"];
        foreach (var name in entries)
            foreach (var path in OnPath(name))
                if (Classify(path,"PATH") is {} item) yield return item;
        foreach (var dir in new[] {Environment.GetEnvironmentVariable("CODEX_INSTALL_DIR"), Standalone,Path.Combine(Roaming,"npm"),
            Path.Combine(Programs,"nodejs"), Path.Combine(User,".local","bin"), Path.Combine(User,"scoop","shims"), Store})
        {
            if (string.IsNullOrEmpty(dir) || !Path.IsPathFullyQualified(dir)) continue;
            foreach (var name in entries)
                if (Classify(Path.Combine(dir,name),"Installation directory") is {} item) yield return item;
            string manifest=Path.Combine(dir,"node_modules","@openai","codex","package.json");
            if (Package(manifest) is {} package) yield return new(package.Bin,"npm package bin",Distribution.Npm,manifest);
        }
        foreach(var path in StandalonePackage.Launchers(home??CodexDirectory.Effective))
            if(Classify(path,"Standalone current launcher") is {} item)yield return item;
    }

    public static async Task<List<Candidate>> AdditionalCandidates(CancellationToken token,Task<string[]>? packages = null)
    {
        if(LocalData.PrivateTools)return [];
        var commands = CommandSources("codex",token); var where = Where("codex",token);
        var candidates = new List<Candidate>();
        void Add(string path,string source) { if (Classify(path,source) is {} item) candidates.Add(item); }
        var npm = NpmPath();
        var prefix = npm == null ? Task.FromResult<string[]>([]) : Query(npm,token,"prefix","-g");
        var root = npm == null ? Task.FromResult<string[]>([]) : Query(npm,token,"root","-g");
        var list = npm == null ? Task.FromResult<string[]>([]) : Query(npm,token,"list","-g","@openai/codex","--depth=0","--json");
        foreach (var path in await commands) Add(path,"Get-Command codex -All");
        foreach (var path in await where) Add(path,"where.exe codex");
        foreach (var path in (await prefix).Where(Path.IsPathFullyQualified))
            foreach(var name in new[]{"codex.cmd","codex.ps1","codex.exe"}) Add(Path.Combine(path,name),"npm prefix -g");
        string? npmVersion=null;
        try
        {
            using var doc=JsonDocument.Parse(string.Join('\n',await list));
            npmVersion=doc.RootElement.GetProperty("dependencies").GetProperty("@openai/codex").GetProperty("version").GetString();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { }
        foreach(var path in (await root).Where(Path.IsPathFullyQualified))
        {
            string manifest=Path.Combine(path,"@openai","codex","package.json");
            if (Package(manifest) is {} package)
            {
                if(npmVersion==package.Version)
                    foreach(var folder in await prefix)LauncherIdentity.RecordGlobal(folder,path,npmVersion);
                candidates.Add(new(package.Bin,npmVersion == package.Version ? "npm root -g + npm list -g" : "npm root -g",Distribution.Npm,manifest));
            }
        }
        foreach (var row in await (packages ?? Packages(token)))
        {
            string[] fields=row.Split('|');
            // Codex Desktop is not an official CLI entry. Only try an explicit CLI package.
            if (fields.Length==3 && fields[0]=="OpenAI.CodexCLI") Add(Path.Combine(fields[2],"codex.exe"),"Windows CLI package");
        }
        return candidates;
    }
    public static Settings ProbeSettings(Settings source, string path)
    {
        var copy=source.Snapshot(); copy.CodexPath=path; copy.WorkingDirectory=Environment.SystemDirectory;
        copy.UseMxcSandbox=false;
        return copy;
    }
    public static async Task<(Installation Install,string Help)> Verify(Candidate item,Settings settings,CancellationToken token,
        bool firstRun=false,bool automatic=false,Action<string>? retrying=null,bool recheck=false)
    {
        var probe=ProbeSettings(settings,item.Path);
        Installation Result(bool ok,string version,string reason) =>
            new(item.Path,version,ok,item.Source,item.Channel,reason,item.Package,item.Alias);
        try
        {
            if(automatic && !LauncherIdentity.CanProbe(ToolId.Codex,item.Path))
                return (Result(false,"",LauncherIdentity.Review),"");
            if(automatic && probe.PowerShellPath!="" && !LauncherIdentity.CanProbe(ToolId.PowerShell,probe.PowerShellPath))
                probe.PowerShellPath="";
            // Staging has a larger cold-start budget. A human action on a
            // previously checked selection gets one extra attempt per timeout.
            // Background discovery keeps the original short deadline.
            using var pin=firstRun?File.OpenRead(item.Path):null;
            async Task<CommandResult> Read(string option,int seconds)
            {
                var info=Processes.Invocation(probe,false,HostMode.Automatic,out var nodeBin,option);
                if(firstRun)
                {
                    ToolActivation.Minimal(info);
                    if(nodeBin!=null)Processes.PinNode(info,nodeBin);
                    ProbeEnvironment.Isolate(info,probe.CodexHome);
                }
                var result=await Processes.Run(info,firstRun?25:seconds,token);
                token.ThrowIfCancellationRequested();
                if(!result.TimedOut || !(firstRun||recheck))return result;
                retrying?.Invoke(option);
                await Task.Delay(firstRun?750:300,token);
                if(firstRun)return await Processes.Run(info,60,token);
                if(automatic && (!LauncherIdentity.CanProbe(ToolId.Codex,item.Path) ||
                    probe.PowerShellPath!="" && !LauncherIdentity.CanProbe(ToolId.PowerShell,probe.PowerShellPath)))
                    return result;
                return await Processes.Run(Processes.Codex(probe,false,option),12,token);
            }
            var version=await Read("--version",5);
            token.ThrowIfCancellationRequested();
            string? number=CapabilityEngine.VersionOf(version);
            if(number==null) return (Result(false,"",version.TimedOut ? "Version timed out" : "Not a working Codex CLI"),"");
            var help=await Read("--help",6);
            token.ThrowIfCancellationRequested();
            if (help.ExitCode!=0 || !CapabilityEngine.Usage(help.Output))
                return (Result(false,number,help.TimedOut?"Help timed out":"Unrecognized command help"),"");
            if (item.Channel==Distribution.Npm && Package(item.Package)?.Version!=number)
                return (Result(false,number,"Package metadata does not match the running version"),"");
            if(item.Channel is Distribution.Standalone or Distribution.Native)
            {
                string? release=StandalonePackage.VerifiedRoot(settings.CodexHome,item.Path,number);
                item=item with {Channel=release==null?Distribution.Native:Distribution.Standalone,Package=release??""};
            }
            return (Result(true,number,"Version and help verified"),help.Output);
        }
        catch(OperationCanceledException){throw;}
        catch {return (Result(false,"","Cannot execute this candidate"),"");}
    }
    public static async Task<List<Installation>> Codex(Settings settings,CancellationToken token=default,
        Action<Installation,string>? found=null,Task<string[]>? packages=null)
    {
        var extra=AdditionalCandidates(token,packages);
        var results=new List<Installation>();
        var seen=new HashSet<string>(Paths);
        async Task Probe(IEnumerable<Candidate> items)
        {
            foreach(var item in items)
            {
                if(!seen.Add(item.Path) || seen.Count>20) continue;
                token.ThrowIfCancellationRequested();
                var (install,help)=await Verify(item,settings,token,automatic:true);
                if (install.Eligible && !results.Any(x=>x.Eligible)) found?.Invoke(install,help);
                results.Add(install);
            }
        }
        await Probe(QuickCandidates(settings.CodexPath,settings.CodexHome));
        var more=await extra;
        await Probe(more);
        return results.Select(r=>r with {Source=string.Join(", ",more.Where(i=>Paths.Equals(i.Path,r.Path)).Select(i=>i.Source).Prepend(r.Source).Distinct())})
            .OrderByDescending(i=>i.Eligible).ToList();
    }

    public static List<string> Browsers()
    {
        var paths=new List<string>();
        foreach(var root in new[]{Programs,Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),Local})
            foreach(var rel in new[]{@"Microsoft\Edge\Application\msedge.exe",@"Google\Chrome\Application\chrome.exe",
                 @"Chromium\Application\chrome.exe",@"Ungoogled Chromium\Application\chrome.exe",@"ungoogled-chromium\chrome.exe",
                 @"Mozilla Firefox\firefox.exe",@"BraveSoftware\Brave-Browser\Application\brave.exe"})
                paths.Add(Path.Combine(root,rel));
        foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine})
        {
            foreach(var file in new[]{"msedge.exe","chrome.exe","firefox.exe","brave.exe"})
            {
                try
                {
                    using var entry=hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\"+file);
                    if (entry?.GetValue(null) is string exe) paths.Add(exe.Trim('"'));
                }
                catch { }
            }
        }
        paths.Add(Browser.DefaultHttps());
        return paths.Where(Browser.Supported).Distinct(Paths).OrderByDescending(p=>Browser.Identify(p)==BrowserKind.Edge).ToList();
    }
}
