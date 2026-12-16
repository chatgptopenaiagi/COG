using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Cog;

public sealed record MachineSummary(string Windows,string Architecture,bool Elevated,long FreeBytes,
    string Network,bool Proxy,bool Configuration,bool Universal,bool Android,string[] Managers,string[] Warnings);
public sealed record SetupSnapshot(MachineSummary Machine,Dictionary<ToolId,ToolStatus> Tools,string Recovery);

public static class SetupInspection
{
    static string Local=>Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string User=>Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static string Programs=>Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    static string Roaming=>Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    public static MachineSummary Machine(string home,string folder)
    {
        bool elevated=new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        bool proxy=new[]{"HTTP_PROXY","HTTPS_PROXY","ALL_PROXY"}.Any(k=>!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(k)));
        try{proxy|=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Internet Settings","ProxyEnable",0) is 1;}catch{}
        string network=NetworkInterface.GetIsNetworkAvailable()?"Network available • publisher not yet contacted":"No network connection";
        try
        {
            var type=Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
            if(type!=null && Activator.CreateInstance(type) is {} manager)
            {
                try{network=((dynamic)manager).IsConnectedToInternet?"Windows reports internet access":"Windows reports offline";}
                finally{System.Runtime.InteropServices.Marshal.ReleaseComObject(manager);}
            }
        }
        catch{}
        var managers=new List<string>();
        foreach(var name in new[]{"winget.exe","choco.exe","scoop.cmd","npm.cmd","bun.exe"})
            if(Discovery.OnPath(name).Any())managers.Add(Path.GetFileNameWithoutExtension(name));
        var warnings=new List<string>();
        foreach(var key in new[]{"CODEX_HOME","CODEX_PATH","NODE_PATH","NPM_CONFIG_PREFIX","JAVA_HOME","ANDROID_HOME","ANDROID_SDK_ROOT","CARGO_HOME","RUSTUP_HOME"})
        {
            string? value=Environment.GetEnvironmentVariable(key);
            if(string.IsNullOrWhiteSpace(value))continue;
            if(key=="CODEX_PATH"?!Discovery.ValidFile(value):value.Split(';',StringSplitOptions.RemoveEmptyEntries).Any(p=>!Directory.Exists(p)))
                warnings.Add(key+" points to an unavailable location.");
        }
        if(Environment.GetEnvironmentVariable("ANDROID_HOME") is {Length:>0} sdk &&
           Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT") is {Length:>0} other && !Discovery.Paths.Equals(sdk,other))
            warnings.Add("The Android SDK roots differ. Check the project's selected SDK.");
        long space=0;
        try{space=new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;}catch{}
        return new($"Windows {(Environment.OSVersion.Version.Build>=22000?"11":"10")} • build {Environment.OSVersion.Version.Build}",
            Tools.Platform,elevated,space,network,proxy,File.Exists(Path.Combine(home,"config.toml")),
            InstrumentRegistry.Read(home,"universal-development-infrastructure.json").State==InstrumentState.AVAILABLE,
            InstrumentRegistry.Read(home,"android-sdk.json").State==InstrumentState.AVAILABLE,[..managers],[..warnings]);
    }
    public static string FileName(ToolId id)=>id switch
    {
        ToolId.Codex=>"codex.exe",ToolId.Acp=>"codex-acp.cmd",ToolId.Node=>"node.exe",ToolId.Npm=>"npm.cmd",ToolId.Npx=>"npx.cmd",
        ToolId.Java=>"java.exe",ToolId.Gradle=>"gradle.bat",ToolId.PowerShell=>"pwsh.exe",ToolId.Git=>"git.exe",ToolId.GitHub=>"gh.exe",
        ToolId.CMake=>"cmake.exe",ToolId.Ninja=>"ninja.exe",ToolId.Rust=>"rustc.exe",ToolId.Cargo=>"cargo.exe",ToolId.Dart=>"dart.exe",
        ToolId.Python=>"python.exe",ToolId.BuildTools=>"MSBuild.exe",ToolId.Android=>"android.exe",ToolId.Flutter=>"flutter.bat",
        ToolId.Go=>"go.exe",ToolId.DotNet=>"dotnet.exe",ToolId.Kotlin=>"kotlinc.bat",ToolId.Sqlite=>"sqlite3.exe",
        ToolId.Llvm=>"clang.exe",ToolId.Ollama=>"ollama.exe",_=>"COG.exe"
    };
    public static IEnumerable<string> Locations(ToolId id)
    {
        if(LocalData.PrivateTools)yield break;
        string file=FileName(id);
        if(id==ToolId.Android)yield return AndroidTools.UserBinary;
        foreach(var name in id switch
        {
            ToolId.Codex=>new[]{file,"codex.cmd","codex.ps1"},ToolId.Acp=>[file,"codex-acp.exe","codex-acp.ps1"],_=>[file]
        })
        {
            foreach(var path in Discovery.OnPath(name))yield return path;
            foreach(var kind in new[]{EnvironmentVariableTarget.User,EnvironmentVariableTarget.Machine})
                foreach(string folder in (Environment.GetEnvironmentVariable("PATH",kind)??"").Split(';',StringSplitOptions.RemoveEmptyEntries))
                {
                    if(Path.IsPathFullyQualified(folder) && folder.StartsWith(@"\\")==false)yield return Path.Combine(folder,name);
                }
            yield return Path.Combine(Local,"Microsoft","WinGet","Links",name);
        }
        string sdk=Environment.GetEnvironmentVariable("ANDROID_HOME")??Path.Combine(Local,"Android","Sdk");
        string[] known=id switch
        {
            ToolId.Codex or ToolId.Acp=>[Path.Combine(Roaming,"npm",id==ToolId.Codex?"codex.cmd":"codex-acp.cmd")],
            ToolId.Node or ToolId.Npm or ToolId.Npx=>[Path.Combine(Programs,"nodejs",file)],
            ToolId.PowerShell=>[Path.Combine(Programs,"PowerShell","7",file),Path.Combine(Local,"Microsoft","WindowsApps",file)],
            ToolId.Git=>[Path.Combine(Programs,"Git","cmd",file),Path.Combine(Local,"Programs","Git","cmd",file)],
            ToolId.GitHub=>[Path.Combine(Programs,"GitHub CLI",file)],
            ToolId.Android=>[Path.Combine(sdk,"cmdline-tools","latest","bin",file)],
            ToolId.Rust or ToolId.Cargo=>[Path.Combine(Environment.GetEnvironmentVariable("CARGO_HOME")??Path.Combine(User,".cargo"),"bin",file)],
            ToolId.Java=>[Path.Combine(Environment.GetEnvironmentVariable("JAVA_HOME")??"","bin",file)],
            ToolId.Go=>[Path.Combine(Programs,"Go","bin",file)],
            ToolId.DotNet=>[Path.Combine(Programs,"dotnet",file)],
            ToolId.Llvm=>[Path.Combine(Programs,"LLVM","bin",file)],
            ToolId.CMake=>[Path.Combine(Programs,"CMake","bin",file)],
            ToolId.Ollama=>[Path.Combine(Local,"Programs","Ollama",file)],
            _=>[]
        };
        foreach(string path in known)yield return path;
        string? root=id switch
        {
            ToolId.Python=>Path.Combine(Local,"Programs","Python"),ToolId.Java=>Path.Combine(Programs,"Eclipse Adoptium"),
            ToolId.BuildTools=>Path.Combine(Programs,"Microsoft Visual Studio"),_=>null
        };
        if(!Directory.Exists(root))yield break;
        foreach(var dir in Directory.EnumerateDirectories(root).OrderDescending().Take(24))
        {
            if(id==ToolId.BuildTools)
                foreach(var edition in new[]{"BuildTools","Community","Professional","Enterprise","Insiders"})
                    yield return Path.Combine(dir,edition,"MSBuild","Current","Bin",file);
            else yield return id==ToolId.Java?Path.Combine(dir,"bin",file):Path.Combine(dir,file);
        }
    }
    public static string? FindSystem(ToolId id)=>Locations(id).FirstOrDefault(p=>Discovery.ValidFile(p) &&
        !(id==ToolId.Python && Discovery.IsAlias(p)) && !(id==ToolId.Android && AndroidTools.Downloader(p)));
    public static Ownership Owner(string path)
    {
        if(path.Contains(@"\WinGet\",StringComparison.OrdinalIgnoreCase) || path.Contains(@"\npm\",StringComparison.OrdinalIgnoreCase) ||
            path.Contains(@"\WindowsApps\",StringComparison.OrdinalIgnoreCase))return Ownership.PackageManager;
        if(path.Contains(@"\node_modules\.bin\",StringComparison.OrdinalIgnoreCase) || path.Contains(@"\.venv\",StringComparison.OrdinalIgnoreCase))
            return Ownership.Project;
        return new[]{Programs,Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),Environment.GetFolderPath(Environment.SpecialFolder.Windows)}
            .Any(dir=>dir!="" && path.StartsWith(dir+"\\",StringComparison.OrdinalIgnoreCase))?Ownership.SystemManaged:Ownership.UserManaged;
    }
    public static async Task<ToolStatus> Probe(ToolId id,string path,Ownership owner,CancellationToken cancel)
    {
        if(!Discovery.ValidFile(path))return new(id,Health.Missing,Path:path,Owner:owner,Detail:"The selected launcher is missing. Choose another or repair.");
        if(id==ToolId.Codex)
        {
            using var sandbox=new ProbeEnvironment();
            var candidate=Discovery.Classify(path,"Installation Center");
            if(candidate==null)return new(id,Health.Damaged,Path:path,Owner:owner,Detail:"Unrecognized launcher.");
            var (info,help)=await Discovery.Verify(candidate,new Settings {CodexHome=sandbox.Home},cancel);
            return new(id,info.Eligible?Health.Verified:Health.Damaged,info.Version,path,owner,info.Detail,Verified:DateTimeOffset.UtcNow,
                Source:info.Channel.ToString(),Capabilities:CapabilityEngine.Commands(help));
        }
        if(id==ToolId.Acp)
        {
            var endpoint=new AcpEndpoint(path,Discovery.NodePath(),null);
            var version=await AcpProtocol.Version(endpoint,cancel);
            return new(id,Health.Verified,version,path,owner,"Version verified. Test the connection to check the protocol.",Verified:DateTimeOffset.UtcNow);
        }
        if(id==ToolId.PowerShell)
        {
            var shell=await Discovery.ProbeShell(path,cancel);
            return new(id,shell.Major>=7?Health.Verified:Health.Incompatible,shell.Version,path,owner,"PowerShell host probe.",Verified:DateTimeOffset.UtcNow);
        }
        string[] args=id switch
        {
            ToolId.Java or ToolId.Kotlin=>["-version"],ToolId.BuildTools=>["-nologo","-version"],
            ToolId.Go=>["version"],ToolId.Flutter=>["--no-version-check","--version","--machine"],
            ToolId.Android=>["--no-metrics","--version"],
            _=>["--version"]
        };
        using var sandbox2=new ProbeEnvironment();
        var psi=Processes.Tool(path,args);
        psi.WorkingDirectory=sandbox2.Home;
        ProbeEnvironment.Isolate(psi,sandbox2.Home);
        if(id==ToolId.Android)AndroidTools.Isolate(psi,sandbox2.Home);
        if(id==ToolId.Dart)psi.Environment["DART_SUPPRESS_ANALYTICS"]="true";
        if(id is ToolId.Java or ToolId.Kotlin or ToolId.Gradle)JvmPath.Isolate(psi);
        if(id is ToolId.Kotlin or ToolId.Gradle)
        {
            if(JvmPath.UnsafeForBatch(path) || LauncherIdentity.Known(ToolId.Java) is not {} java || JvmPath.UnsafeForBatch(java))
                return new(id,Health.Untested,Path:path,Owner:owner,Detail:"Review the JDK and command script paths. "+JvmPath.LocationHelp);
            psi.Environment["JAVA_HOME"]=JvmPath.Home(java);
            psi.Environment["GRADLE_USER_HOME"]=Path.Combine(sandbox2.Home,"gradle");
        }
        if(id is ToolId.Npm or ToolId.Npx && Discovery.NodePath() is {} node)
            ProbeEnvironment.Prepend(psi,Path.GetDirectoryName(node)!);
        if(id is ToolId.Rust or ToolId.Cargo)
        {
            psi.Environment["RUSTUP_AUTO_INSTALL"]="0";
            psi.Environment["RUSTUP_NO_UPDATE_CHECK"]="1";
        }
        var result=await Processes.Run(psi,id==ToolId.Android?60:10,cancel);
        cancel.ThrowIfCancellationRequested();
        var versionText=id==ToolId.Git?result.Output.Replace(".windows.",".",StringComparison.OrdinalIgnoreCase):result.Output;
        string versionFound=Regex.Match(versionText,@"(?<!\d)\d{1,5}\.\d{1,6}(?:\.\d{1,9}){0,3}").Value;
        bool passed=result.ExitCode==0 && versionFound!="" && (id!=ToolId.Npm || RuntimeInstaller.NpmCli(path)!=null);
        return new(id,passed?Health.Verified:Health.Damaged,versionFound,path,owner,passed?"Version command passed.":
            result.TimedOut?"The version check timed out.":"Launcher or package did not verify.",Verified:DateTimeOffset.UtcNow);
    }
    public static async Task<SetupSnapshot> Read(InstallStore store,Settings settings,IEnumerable<ToolId> selection,
        bool thorough,CancellationToken cancel,IReadOnlyDictionary<ToolId,ToolStatus>? verified=null)
    {
        var index=store.Load();
        var machine=Machine(settings.CodexHome,index.Location);
        var recovery=store.Pending()!=null?"An interrupted transaction needs review.":Directory.Exists(store.Cache) &&
            Directory.EnumerateFiles(store.Cache,"*.part").Any()?"Partial downloads found. Retry to resume.":"";
        var statuses=new System.Collections.Concurrent.ConcurrentDictionary<ToolId,ToolStatus>();
        var requested=selection.Distinct().ToArray();
        var tools=requested.Concat(requested.Select(id=>index.Selected(id)?.Runtime).OfType<ToolId>()).Distinct();
        await Parallel.ForEachAsync(tools,new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=cancel},async (id,ct)=>
        {
            string? path=null;
            var owner=Ownership.Unknown;
            try
            {
                if(id==ToolId.Cog)
                {
                    statuses[id]=new(id,Health.Verified,typeof(InstallStore).Assembly.GetName().Version!.ToString(3),
                        Environment.ProcessPath??"",Ownership.UserManaged,"Running application",Tools.Platform,DateTimeOffset.UtcNow);return;
                }
                var receipt=index.Selected(id);
                path=index.Executable(id);
                if(id==ToolId.BuildTools && path==null && await VisualStudioPackages.Inspect(ct) is {} studio)
                {statuses[id]=studio;return;}
                if(path==null && verified?.GetValueOrDefault(id) is { Working:true } existing && Discovery.ValidFile(existing.Path))
                {statuses[id]=existing;return;}
                bool configured=path!=null;
                path??=id switch
                {
                    ToolId.Codex=>Discovery.QuickCandidates(settings.CodexPath,settings.CodexHome).FirstOrDefault()?.Path,
                    ToolId.PowerShell=>Discovery.ValidFile(settings.PowerShellPath)?settings.PowerShellPath:FindSystem(id),
                    _=>FindSystem(id)
                };
                if(path==null){statuses[id]=new(id,Health.Missing,Detail:"No matching installation found.");return;}
                owner=receipt!=null || configured && !index.External.ContainsKey(id)?Ownership.CogManaged:Owner(path);
                if(receipt!=null)
                {
                    if(!File.Exists(path) || await InstallFiles.Hash(path,ct)!=receipt.Fingerprint)
                        throw new InvalidDataException("This private program is missing or has changed. Repair it before use.");
                    if(id==ToolId.Acp && (index.AcpCodex??receipt.ExternalCodex) is {} cli &&
                        !LauncherIdentity.CanProbe(ToolId.Codex,cli,index))
                    {
                        statuses[id]=new(id,index.AcpCodex!=null?Health.Untested:Health.Damaged,receipt.Version,path,owner,
                            index.AcpCodex!=null?"The Codex override changed. Review it in Codex ACP or test the adapter default.":
                            "The shared Codex launcher is missing or changed. Repair ACP to resolve a compatible dependency.");return;
                    }
                    if(thorough)await new InstallEngine(store,new()).VerifyReceipt(receipt,index,ct,useOverride:true);
                    statuses[id]=new(id,Health.Verified,receipt.Version,path,owner,thorough?"All recorded files and runtime verified.":
                        "Launcher fingerprint matches the verified installation.",receipt.Architecture,
                        thorough?DateTimeOffset.UtcNow:receipt.VerifiedAt,receipt.Publisher,receipt.Capabilities);return;
                }
                if(!LauncherIdentity.CanProbe(id,path,index))
                {
                    if(!configured)
                    {
                        var known=id==ToolId.Codex
                            ? Discovery.QuickCandidates("",settings.CodexHome).FirstOrDefault(c=>LauncherIdentity.CanProbe(id,c.Path,index))?.Path
                            : LauncherIdentity.Known(id);
                        if(known!=null){path=known;owner=Owner(path);}
                    }
                    if(!LauncherIdentity.CanProbe(id,path,index))
                    {
                        statuses[id]=new(id,owner==Ownership.CogManaged?Health.Damaged:Health.Untested,Path:path,Owner:owner,Detail:LauncherIdentity.Review);
                        return;
                    }
                }
                var probe=await Probe(id,path,owner,ct);
                if(id==ToolId.Acp && thorough)
                {
                    var result=await AcpProtocol.Test(new(path,Discovery.NodePath(),index.AcpCodex),ct,index:index);
                    probe=probe with {Capabilities=result.Capabilities,Detail=result.Summary};
                }
                if(id==ToolId.Codex && !probe.Working)
                    foreach(var next in Discovery.QuickCandidates("",settings.CodexHome).Where(c=>!Discovery.Paths.Equals(c.Path,path)).DistinctBy(c=>c.Path).Take(5))
                    {
                        if(!LauncherIdentity.CanProbe(id,next.Path,index))continue;
                        var another=await Probe(id,next.Path,Owner(next.Path),ct);
                        if(another.Working){probe=another with {Detail="A working alternative was found. Review the selected launcher."};break;}
                    }
                statuses[id]=probe;
            }
            catch(OperationCanceledException){throw;}
            catch(Exception e){statuses[id]=new(id,Health.Damaged,Path:path??"",Owner:owner,Detail:SetupMessages.Describe(e));}
        });
        // Wait for this scan's independent probes. A valid script hash alone
        // cannot establish that its runtime still works or meets its constraints.
        foreach(var id in requested)
        {
            if(index.Selected(id) is not {Runtime:{} dependency} receipt ||
                !statuses.TryGetValue(dependency,out var parent) || parent.Working && receipt.Accepts(parent.Version))continue;
            if(!statuses[id].Working)
            {
                if(statuses[id].Status!=Health.Damaged)continue;
                try
                {
                    if(await InstallFiles.Fingerprint(receipt.Directory,cancel)!=receipt.TreeHash)continue;
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException){continue;}
            }
            statuses[id]=new(id,Health.Incompatible,receipt.Version,receipt.FullName,Ownership.CogManaged,
                "The package needs a working, compatible "+dependency.Label()+". Repair the runtime and recheck this package.",
                receipt.Architecture,receipt.VerifiedAt,receipt.Publisher){MissingRuntime=dependency};
        }
        return new(machine,new(statuses),recovery);
    }
}
