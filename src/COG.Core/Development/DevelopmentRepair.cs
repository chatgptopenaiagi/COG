using System.Text;
using System.Text.RegularExpressions;

namespace Cog;

public sealed record SupplierStep(string Id,string Package,string Version,string ManagerKey,string Folder,string? JavaKey,string Finding)
{
    public bool Android=>Id is not ("rustfmt" or "clippy" or "cargo");
}
public sealed record DevelopmentPlan(InstallRequest? Setup,SupplierStep[] External,string[] Notes,long Revision,string AndroidLookup="")
{
    public bool HasWork=>Setup!=null||External.Length!=0||AndroidLookup!="";
    public string Summary(DevelopmentState state)
    {
        var lines=new StringBuilder();
        if(AndroidLookup!="")lines.AppendLine("Check Google's stable SDK package list using the verified Android CLI. "+
            "The lookup runs in a temporary SDK directory. Review the resolved packages before installation.");
        if(Setup!=null)
        {
            lines.AppendLine("Review installation sources, download sizes and changes in Installation Center.");
            foreach(var id in Setup.Selection)lines.AppendLine("  "+id.Label()+"   "+(Setup.Constraints?.GetValueOrDefault(id)??""));
        }
        foreach(var step in External)
        {
            lines.AppendLine(step.Finding).AppendLine("  Install "+step.Package+" using "+state.Find(step.ManagerKey)?.Path)
                .AppendLine("  Location    "+step.Folder)
                .AppendLine("  Download through "+(step.Android?"Android SDK Manager":"Rustup")+". Size determined by its package manager.");
        }
        if(External.Length>0)lines.AppendLine("Only requested packages will be submitted. No permanent environment edits by COG. "+
            "Other projects sharing the SDK may see new components. The original manager controls licenses, dependencies and rollback. "+
            "Once started, finish or cancel its current step there.");
        foreach(string note in Notes)lines.AppendLine(note);
        if(!HasWork && Notes.Length==0)lines.AppendLine("No missing or damaged requirements were detected.");
        return lines.ToString().Trim();
    }
}
public sealed class DevelopmentRepair(string root)
{
    static bool Numeric(string value)=>Regex.IsMatch(value,@"\A\d{1,5}(?:\.\d{1,10}){0,3}\z");
    public static string Package(string id,string version,string recorded="")
    {
        if(id is "rustfmt" or "clippy" or "cargo")return id;
        if(id=="system-image" && Regex.IsMatch(recorded,@"\Asystem-images;android-\d{1,3}(?:\.\d+)?;[a-z0-9_]{2,52};[a-z0-9_-]{2,32}\z"))
            return recorded;
        if(id=="platform-tools")return "platform-tools";
        if(id=="cmdline-tools")return "cmdline-tools;latest";
        if(!Numeric(version))return "";
        return id switch
        {
            "platform"=>"platforms;android-"+version,
            "android-cmake"=>"cmake;"+version,
            "ndk"=>"ndk;"+version,
            "build-tools"=>"build-tools;"+version,
            _=>""
        };
    }
    static bool MatchesSdk(DevelopmentTool tool,string sdk)=>tool.Id=="android" && tool.Sdk=="" ||
        tool.Id is "android" or "sdkmanager" && Discovery.Paths.Equals(tool.Sdk,sdk);
    static bool KnownSdk(DevelopmentState state,string folder,string profileRoot)=>
        Discovery.Paths.Equals(folder,AndroidTools.PrivateSdk(profileRoot)) ||
        DevelopmentSources.SafeDirectory(folder) && state.Instruments.Any(r=>r.Id=="android-sdk" &&
            Discovery.Paths.Equals(r.Sdk,folder) && r.Sdk!="" && (r.Available || r.Condition==ToolCondition.Incomplete) &&
            (Directory.Exists(Path.Combine(folder,"cmdline-tools")) || Directory.Exists(Path.Combine(folder,"platforms")) ||
             Directory.Exists(Path.Combine(folder,"platform-tools")) || Directory.Exists(Path.Combine(folder,"ndk"))));
    public static DevelopmentPlan Plan(DevelopmentState state,IEnumerable<Resolution> requests,PlanAction action,string sdkRoot="",
        AndroidCatalog? catalog=null,string? profileRoot=null)
    {
        profileRoot??=LocalData.Root;
        string lookup="";
        var ids=new HashSet<ToolId>();var constraints=new Dictionary<ToolId,string>();
        var steps=new List<SupplierStep>();var notes=new List<string>();
        var items=requests.Where(r=>!r.Requirement.Optional).ToArray();
        foreach(var row in items)
        {
            string id=row.Requirement.Id;
            var tool=row.Tool;
            var name=row.Requirement.Name;
            bool failed=row.Condition is ToolCondition.VerificationFailed or ToolCondition.Damaged or ToolCondition.Missing
                or ToolCondition.Incomplete or ToolCondition.Incompatible;
            if(action!=PlanAction.Update && row.Satisfied && !failed)continue;
            if(row.Condition==ToolCondition.VerificationFailed && tool?.Owner!=Ownership.CogManaged)
            {
                notes.Add(name+" failed a test. Review the failing command and dependent tools first. No automatic reinstallation.");continue;
            }
            string version=row.Requirement.Version!=""?row.Requirement.Version:tool?.Version??"";
            if(id is "cargo" or "clippy" or "rustfmt" or "rustdoc" or "cargo-fmt" &&
                (tool?.Owner==Ownership.CogManaged || state.Select("rustc")?.Owner==Ownership.CogManaged))
            {
                ids.Add(ToolId.Rust);continue;
            }
            string package=Package(id,version,tool?.Package??"");
            bool android=AndroidCatalog.Handles(id) || id=="system-image" && package!="";
            if((android || package!="") && action!=PlanAction.Update)
            {
                bool rust=id is "rustfmt" or "clippy" or "cargo";
                string sdk=sdkRoot!=""?sdkRoot:tool?.Sdk is {Length:>0} pick?pick:
                    state.Select("android-sdk")?.Sdk??state.Instruments.FirstOrDefault(r=>r.Id=="android-sdk" &&
                    r.Condition==ToolCondition.Incomplete)?.Sdk??AndroidTools.PrivateSdk(profileRoot);
                if(!rust && !KnownSdk(state,sdk,profileRoot))
                {
                    notes.Add("The target is not a recognized Android SDK. Scan the SDK folder or review the project's SDK selection. No changes were made to "+sdk+".");
                    continue;
                }
                var manager=rust?state.Select("rustup"):
                    state.Instruments.Where(r=>r.ActiveAllowed && MatchesSdk(r,sdk) && !AndroidTools.Downloader(r.Path))
                        .OrderByDescending(r=>r.Id=="android").ThenByDescending(r=>r.Preferred).FirstOrDefault();
                var java=manager?.Id=="sdkmanager"?state.Select("java",">=17"):null;
                if(manager is not {ActiveAllowed:true} || manager.Id=="sdkmanager" && java is not {ActiveAllowed:true})
                {
                    if(!rust && manager==null && state.Select("android")==null)ids.Add(ToolId.Android);
                    if(manager?.Id=="sdkmanager" && java==null)ids.Add(ToolId.Java);
                    if(rust && state.Select("rustup")==null)ids.Add(ToolId.Rust);
                    notes.Add("Verify the "+(rust?"Rustup toolchain":"Android CLI or SDK manager and its JDK")+" before installing "+name+".");
                    continue;
                }
                if(android && id!="system-image" && manager.Id=="android")
                {
                    if(catalog==null)
                    {
                        lookup=manager.Key;
                        notes.Add("Find "+row.Requirement.Display+" for "+sdk+".");
                        continue;
                    }
                    string pin=row.Requirement.Version!=""?row.Requirement.Version:
                        tool?.Condition==ToolCondition.Incomplete && id is "ndk" or "android-cmake" or "platform" or "build-tools"?version:"";
                    var selected=catalog.Select(id,pin);
                    if(selected==null){notes.Add("No compatible stable SDK package for "+row.Requirement.Display+". Other versions were preserved.");continue;}
                    id=selected.Id;version=selected.Version;package=selected.Package;
                }
                else if(android)
                {
                    id=AndroidCatalog.Part(id);
                    package=Package(id,version,tool?.Package??"");
                    if(package=="")
                    {
                        if(state.Select("android")==null)ids.Add(ToolId.Android);
                        notes.Add("Select a full Android CLI to look up a stable package for "+name+".");continue;
                    }
                }
                steps.Add(new(id,package,version,manager.Key,rust?manager.EnvironmentRoot:sdk,java?.Key,
                    name+"   •   "+row.Condition));
                continue;
            }
            if(row.Product is not {} product)
            {
                notes.Add(name+" requires a selection in its own tool manager. "+row.Decision);
                continue;
            }
            if(action==PlanAction.Update && (tool?.Owner!=Ownership.CogManaged || !tool.Preferred))
            {
                notes.Add("To change "+name+", use its existing manager or choose a separate private version in Installation Center.");
                continue;
            }
            if(row.Requirement.Version!="" && id is not ("cl" or "msbuild" or "windows-sdk" or "pip" or "javac" or "jar"))
            {
                if(constraints.TryGetValue(product,out var previous) && previous!=row.Requirement.Version)
                    throw new InvalidOperationException("This request has conflicting version requirements. Select a single version for the tool.");
                constraints[product]=row.Requirement.Version;
            }
            ids.Add(product);
        }
        if(ids.Contains(ToolId.Flutter))ids.Remove(ToolId.Dart);
        if(ids.Contains(ToolId.Rust))ids.Remove(ToolId.Cargo);
        var setup=ids.Count>0?new InstallRequest(ids.Order().ToArray(),action,Constraints:constraints):null;
        return new(setup,steps.DistinctBy(r=>(r.ManagerKey,r.Package,r.Folder)).ToArray(),notes.Distinct().ToArray(),state.Revision,lookup);
    }
    public async Task Execute(DevelopmentPlan accepted,IProgress<string>? progress,CancellationToken cancel)
    {
        var store=new InstallStore(root);
        using var guard=store.Acquire();
        var state=new DevelopmentRegistry(root).Load();
        if(state.Revision!=accepted.Revision || store.Pending()!=null || accepted.AndroidLookup!="")
            throw new InvalidOperationException("The selected environment changed or another operation needs recovery. Rescan before proceeding.");
        var installs=store.Load();
        foreach(var step in accepted.External)
        {
            cancel.ThrowIfCancellationRequested();
            var manager=state.Find(step.ManagerKey)??throw new InvalidOperationException("The selected package manager disappeared.");
            if(Package(step.Id,step.Version,step.Package)!=step.Package || step.Package=="" ||
               (step.Android?!MatchesSdk(manager,step.Folder) || !KnownSdk(state,step.Folder,root) || AndroidTools.Downloader(manager.Path):
                    manager.Id!="rustup" || !Discovery.Paths.Equals(manager.EnvironmentRoot,step.Folder)))
                throw new InvalidDataException("This package selection needs review.");
            await DevelopmentIdentity.Recheck(manager,cancel);
            var jdk=state.Find(step.JavaKey??"");
            if(manager.Id=="sdkmanager" && (jdk==null || jdk.Id!="java"))throw new InvalidDataException("The selected JDK is no longer available.");
            var scope=await new ToolActivation(state).Prepare(jdk==null?[manager]:[manager,jdk],cancel,false);
            string[] arguments=manager.Id switch
            {
                "rustup"=>["component","add",step.Package],
                "android"=>AndroidTools.InstallArguments(step.Folder,step.Package),
                _=>["--sdk_root="+step.Folder,step.Package]
            };
            var psi=Processes.Tool(ScopedEnvironment.CommandPath(manager),arguments);scope.Apply(psi);
            if(step.Android)
            {
                JvmPath.Isolate(psi);
                psi.Environment["ANDROID_HOME"]=psi.Environment["ANDROID_SDK_ROOT"]=step.Folder;
            }
            var product=step.Android?ToolId.Android:ToolId.Rust;
            var journal=new PendingInstall(Guid.NewGuid(),DateTimeOffset.UtcNow,PlanAction.Repair,product,InstallStage.Installing,
                Guid.NewGuid(),"",step.Version,step.Android?"Android SDK manager":"Rustup",manager.Path,manager.Fingerprint,
                installs.Location,installs.Revision,true);
            progress?.Report("Finish any package manager prompts for "+step.Package+".");
            store.Record(journal);
            int? code=null;bool verified=false;
            try
            {
                if(step.Android)
                {
                    if(Discovery.Paths.Equals(step.Folder,AndroidTools.PrivateSdk(root)))InstallFiles.DirectorySafe(step.Folder);
                    if(!DevelopmentSources.SafeDirectory(step.Folder))throw new InvalidOperationException("The SDK path is unavailable.");
                    string current=step.Folder;
                    foreach(string part in step.Package.Split(';'))
                    {
                        current=InstallFiles.Child(current,part);
                        InstallFiles.NoLink(current);
                    }
                }
                code=await WindowsPackages.Handoff(psi,cancel);
                if(code!=0)throw new InvalidOperationException("The package manager did not complete successfully. Review it before retrying.");
                store.Record(journal with {Stage=InstallStage.Validating});
                if(step.Android)
                {
                    var found=new List<SourceHint>();
                    AndroidInventory.Collect(step.Folder,found.Add,(_,_)=>{},cancel);
                    verified=found.Any(h=>h.Id==step.Id && h.Condition!=ToolCondition.Incomplete &&
                        (step.Version=="" || DevelopmentRegistry.VersionMatches(h.Version,step.Version)) &&
                        Discovery.Paths.Equals(h.Package,step.Package) && DevelopmentSources.SafeFile(h.Path));
                }
                else
                {
                    var check=Processes.Tool(manager.Path,["component","list","--installed"]);
                    scope.Apply(check);check.WorkingDirectory=Environment.SystemDirectory;
                    var result=await Processes.Run(check,30,cancel);
                    verified=result.ExitCode==0 && Regex.IsMatch(result.Output,@"(?m)^"+Regex.Escape(step.Package)+@"(?:-|$)");
                }
                if(!verified)throw new InvalidOperationException("The requested package is still missing or incomplete. Inspect its manager. Other versions were preserved.");
            }
            finally
            {
                store.Append(new(journal.Operation,journal.Started,product,PlanAction.Repair,"",step.Version,verified?step.Version:"",
                    journal.Source,step.Android?"Android package metadata":"Installed Rustup component list",
                    (DateTimeOffset.UtcNow-journal.Started).TotalSeconds,code,verified?InstallStage.Completed:InstallStage.RecoveryRequired,
                    "Use the external package manager to review "+step.Package+"."));
                store.ClearPending();
            }
        }
    }
}
