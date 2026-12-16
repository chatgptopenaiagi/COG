namespace Cog;

// Resolve the graph against one immutable discovery snapshot. No downloads or installation
// are started until the person accepts the resulting versions and ownership changes.
public sealed class InstallPlanner(IReleaseSource catalog)
{
    // See the running-JVM column in Gradle's compatibility matrix. For
    // unknown Gradle releases, defer the verdict to the runtime probe.
    public static bool JavaSupported(string gradle,string java)
    {
        var tool=Discovery.ParseVersion(gradle);
        int jdk=Discovery.ParseVersion(java).Major;
        if(tool.Major!=9)return true;
        int max=tool.Minor switch{ <1=>24,<4=>25,<8=>26,_=>27 };
        return jdk>=17 && jdk<=max;
    }
    public static ToolId[] Order(IEnumerable<ToolId> selection,Func<ToolId,ToolId[]> requirements)
    {
        var path=new HashSet<ToolId>();
        var done=new HashSet<ToolId>();
        var order=new List<ToolId>();
        void Visit(ToolId id)
        {
            if(done.Contains(id))return;
            if(!path.Add(id))throw new InvalidOperationException("Dependency cycle at "+id.Label()+".");
            foreach(var dependency in requirements(id))Visit(dependency);
            path.Remove(id);done.Add(id);order.Add(id);
        }
        foreach(var id in selection.Distinct().Order())Visit(id);
        return [..order];
    }
    public static ToolId[] Dependencies(ToolId id,SourceKind source)=>id switch
    {
        ToolId.Codex when source==SourceKind.Npm=>[ToolId.Node,ToolId.Npm],
        ToolId.Acp=>[ToolId.Node,ToolId.Npm],
        ToolId.Npm=>[ToolId.Node],ToolId.Npx=>[ToolId.Npm],
        ToolId.Cargo=>[ToolId.Rust],ToolId.Flutter=>[ToolId.Git],
        ToolId.Gradle or ToolId.Kotlin=>[ToolId.Java],_=>[]
    };
    public async Task<InstallPlan> Plan(InstallRequest request,InstallIndex index,
        IReadOnlyDictionary<ToolId,ToolStatus> current,CancellationToken cancel)
    {
        if(request.Selection.Length==0)throw new InvalidOperationException("Select a component first.");
        var list=new List<PlanEntry>();
        var predicted=new Dictionary<ToolId,ToolStatus>(current);
        var resolved=new Dictionary<ToolId,PackageRelease>();
        var roots=request.Selection.Distinct().Where(id=>!request.ManagedOnly || index.Selected(id)!=null).ToArray();
        ToolStatus Status(ToolId id)=>predicted.GetValueOrDefault(id)??new(id,Health.Missing);
        string Requested(ToolId id)=>request.Versions?.GetValueOrDefault(id)??index.Pins.GetValueOrDefault(id)??"";
        bool MeetsTarget(ToolId id,string version)=>request.Constraints?.GetValueOrDefault(id) is not {Length:>0} wanted ||
            DevelopmentRegistry.VersionMatches(version,wanted);
        bool Satisfied(ToolId id)
        {
            var status=Status(id);
            if(!status.Working || !MeetsTarget(id,status.Version))return false;
            if(roots.Contains(id) && request.Action==PlanAction.Update)return false;
            if(roots.Contains(id) && Requested(id) is {Length:>0} wanted && wanted!=status.Version &&
                !(ReleaseCatalog.IsSeries(id,wanted) && DevelopmentRegistry.VersionMatches(status.Version,wanted)))return false;
            return true;
        }
        SourceKind Channel(ToolId id)=>id switch
        {
            ToolId.Acp or ToolId.Npm=>SourceKind.Npm,
            _ when request.Source==SourceKind.WinGet && roots.Contains(id) && id.PackageId()!=null=>SourceKind.WinGet,
            ToolId.Codex when request.Source==SourceKind.Npm || request.Action!=PlanAction.Install &&
                index.Selected(id)?.Package==ReleaseCatalog.Cli=>SourceKind.Npm,
            _=>SourceKind.Native
        };
        InstallReceipt? Retain(ToolId id)
        {
            if(request.Action is not (PlanAction.Install or PlanAction.Repair) ||
                Status(id).MissingRuntime is not {} runtime || index.Selected(id) is not {} receipt ||
                receipt.Runtime!=runtime || !MeetsTarget(id,receipt.Version))return null;
            var version=Requested(id);
            return version=="" || version==receipt.Version?receipt:null;
        }
        ToolId[] Children(ToolId id)
        {
            if(Satisfied(id))return [];
            if(Retain(id)?.Runtime is {} runtime)return [runtime];
            if(id==ToolId.Dart && roots.Contains(ToolId.Flutter))return [ToolId.Flutter];
            return Dependencies(id,Channel(id));
        }
        async Task<PackageRelease> Resolve(ToolId id)
        {
            if(resolved.TryGetValue(id,out var item))return item;
            string version=Requested(id);
            if(request.Action==PlanAction.Repair && version=="" && index.Selected(id) is {} prior && MeetsTarget(id,prior.Version) &&
                roots.Select(Retain).OfType<InstallReceipt>().Where(r=>r.Runtime==id).All(r=>r.Accepts(prior.Version)))
                version=prior.Version;
            if(version=="" && Channel(id)==SourceKind.Native)
            {
                string? constraint=request.Constraints?.GetValueOrDefault(id);
                if(request.Action==PlanAction.Update && string.IsNullOrEmpty(constraint))
                    version=ReleaseCatalog.UpdateLine(id,Status(id).Version);
                else if(constraint is {Length:>0} && System.Text.RegularExpressions.Regex.IsMatch(constraint,@"^\d+(\.\d+){0,3}(\+\d+)?$"))
                {
                    if(ReleaseCatalog.IsSeries(id,constraint) || constraint.Count(c=>c=='.')>=2 &&
                        id is ToolId.DotNet or ToolId.Python or ToolId.Go or ToolId.Rust or ToolId.CMake or ToolId.Gradle or ToolId.Kotlin or ToolId.Flutter or ToolId.Node)
                        version=constraint;
                }
            }
            var release=await catalog.ResolveRequirement(id,version,Channel(id),request.Preview,
                request.Constraints?.GetValueOrDefault(id),cancel);
            if(release.Id!=id || version!="" && release.Version!=version &&
                !(ReleaseCatalog.IsSeries(id,version) && DevelopmentRegistry.VersionMatches(release.Version,version)))
                throw new InvalidDataException("A publisher changed the requested version. Refresh and retry.");
            resolved[id]=release;return release;
        }
        // A self-update hands off to Inno Setup and closes this process.
        // COG is never a runtime prerequisite, so it must always be last.
        var order=Order(roots,Children).OrderBy(id=>id==ToolId.Cog).ToArray();
        foreach(var id in order.Where(i=>i==ToolId.Acp || i==ToolId.Codex && Channel(i)==SourceKind.Npm ||
            i==ToolId.Npm && roots.Contains(i) && request.Action==PlanAction.Update))
            if(!Satisfied(id) && Retain(id)==null)await Resolve(id);
        var retained=order.Select(Retain).OfType<InstallReceipt>().ToArray();
        bool Compatible(string version)=>resolved.Values.SelectMany(r=>r.NodeRanges??[]).All(r=>Tools.Satisfies(version,r)) &&
            retained.Where(r=>r.Runtime==ToolId.Node).All(r=>r.Accepts(version));
        foreach(var id in order)
        {
            cancel.ThrowIfCancellationRequested();
            var present=Status(id);
            var role=roots.Contains(id) && !Tools.Essentials.Contains(id) ? Requirement.Optional:Requirement.Required;
            var edges=Children(id);
            bool nodeConflict=id==ToolId.Node && present.Working && !Compatible(present.Version);
            void Keep(string reason,bool blocked=false)=>list.Add(new(id,role,
                present.Source=="Included"?current.GetValueOrDefault(id)??new(id,Health.Missing):present,null,edges,reason,Blocked:blocked));
            if(edges.Any(dep=>list.Any(e=>e.Id==dep && e.Blocked))){Keep("Required dependency unavailable.",true);continue;}
            if(present.Status==Health.Untested && present.Path!="")
            {
                Keep(id==ToolId.Acp && index.AcpCodex!=null?present.Detail:
                    "An existing installation needs review. Select it in Manage locations before changing this component.",true);continue;
            }
            if(Retain(id) is {Runtime:{} runtime} receipt)
            {
                var parent=Status(runtime);
                if(!parent.Working || !receipt.Accepts(parent.Version))
                {Keep("Choose a compatible "+runtime.Label()+" version before retrying.",true);continue;}
                Keep("Keep this private package. Recheck it with the repaired "+runtime.Label()+" runtime.");
                predicted[id]=present with {Status=Health.Verified,MissingRuntime=null};
                continue;
            }
            if(Satisfied(id) && !nodeConflict)
            {
                Keep(present.Source=="Included" ? "Version "+present.Version+" is included with the planned runtime.":"Already satisfied. Keep this installation.");continue;
            }
            if(id is ToolId.Npx or ToolId.Cargo)
            {
                var parent=id==ToolId.Npx?ToolId.Npm:ToolId.Rust;
                if(Status(parent).Source=="Planned" || Status(parent).Source=="Included")
                {Keep("Provided by "+parent.Label()+".");continue;}
                if(id==ToolId.Npx)
                {
                    var npm=await Resolve(ToolId.Npm);
                    list.RemoveAll(e=>e.Id==ToolId.Npm);
                    list.Add(new(ToolId.Npm,Requirement.Required,Status(ToolId.Npm),npm,[ToolId.Node],"Rebuild npm and its missing npx launcher privately."));
                    Keep("Provided by npm.");continue;
                }
                Keep("The existing Rust installation is missing Cargo. Repair it with its original Rustup owner.",true);continue;
            }
            if(request.Action==PlanAction.Update && roots.Contains(id) && !present.Working)
            {Keep("Choose Install or Repair for a missing component.",true);continue;}
            var release=await Resolve(id);
            if(!MeetsTarget(id,release.Version))
            {Keep("Available version "+release.Version+" does not satisfy this project's version constraint. Choose a matching release or select another local version.",true);continue;}
            if(id==ToolId.Node && !Compatible(release.Version))
            {Keep("This Node.js version is incompatible with the selected package constraints. Choose a compatible LTS.",true);continue;}
            if(id==ToolId.Gradle && !JavaSupported(release.Version,Status(ToolId.Java).Version))
            {Keep("Gradle 9 needs a compatible JVM. Select a supported JDK and review this plan again.",true);continue;}
            if(id is ToolId.Gradle or ToolId.Kotlin && release.Format==PackageFormat.Zip &&
                (JvmPath.UnsafeForBatch(index.Location) || JvmPath.UnsafeForBatch(Status(ToolId.Java).Path)))
            {Keep("This install path is unsafe for the publisher's command script. "+JvmPath.LocationHelp,true);continue;}
            if(id!=ToolId.Node && release.NodeRanges is {Length:>0} ranges && ranges.Any(r=>!Tools.Satisfies(Status(ToolId.Node).Version,r)))
            {Keep("A compatible Node.js runtime is required. Review the Node.js version pin.",true);continue;}
            if(request.Action==PlanAction.Update && present.Working)
            {
                if(!Tools.Newer(release.Version,present.Version) && !request.Preview || present.Version==release.Version)
                {Keep("No newer compatible stable release.");continue;}
                if(index.Ignored.GetValueOrDefault(id)==release.Version && Requested(id)=="")
                {Keep("This release is ignored.");continue;}
            }
            if(release.Format==PackageFormat.WinGet && present.Owner==Ownership.CogManaged)
            {Keep("A private installation is active. Update it privately or select an existing WinGet installation.",true);continue;}
            if(release.Format==PackageFormat.Setup && !Tools.Newer(release.Version,present.Version))
            {Keep("The COG updater only installs a newer release. Use the original release installer for an intentional downgrade.",true);continue;}
            if(release.Format==PackageFormat.WinGet && present.Working && !await WindowsPackages.Owns(release,cancel))
            {Keep("The current installation could not be tied to this WinGet package. Use its owner or a private version.",true);continue;}
            if(release.Format==PackageFormat.BuildTools && present.Status!=Health.Missing)
            {
                if(!present.Source.StartsWith("Microsoft.VisualStudio.Product.",StringComparison.Ordinal) ||
                    present.Working && present.Source!="Microsoft.VisualStudio.Product.BuildTools")
                {Keep("Manage this edition in Microsoft Visual Studio Installer. No additional copy will be installed.",true);continue;}
                release=release with{Files=[],Version=present.Working?release.Version:present.Version};
            }
            string? useCli=null;
            string decision=release.Format switch
            {
                PackageFormat.WinGet=>"WinGet manages this change. Its installer may request authorization, licenses or a restart. No COG rollback.",
                PackageFormat.BuildTools=>(present.Status==Health.Missing?"Start Microsoft Build Tools setup":
                    (present.Working?"Update the existing Build Tools instance":"Modify the existing "+present.Source+" workload")+" at "+present.Path)+
                    (present.Working?".":". Request Desktop development with C++ and recommended components, including the x64 compiler and Windows SDK.")+
                    " Machine-wide change. Review size, licenses, elevation and restart prompts in Visual Studio Installer. Use that installer for recovery. No automatic COG rollback.",
                PackageFormat.Setup=>"Run the verified COG setup after closing this window. Your settings are retained.",
                _ when present.Owner==Ownership.CogManaged=>"Validate a new private version and retain the previous one.",
                _ when present.Path!=""=>"Use a private version in COG. Keep the existing installation untouched.",
                _=>"Install a private version for this account."
            };
            if(id==ToolId.Acp)
            {
                var cli=Status(ToolId.Codex);
                if(cli.Working && release.CodexRange!=null && Tools.Satisfies(cli.Version,release.CodexRange) &&
                    (cli.Source=="Planned" && Channel(ToolId.Codex)==SourceKind.Native ||
                     Path.GetExtension(cli.Path).ToLowerInvariant() is ".cmd" or ".exe"))
                {
                    useCli=cli.Source=="Planned"?"@active":cli.Path;
                    release=release with { Files=release.Files.Where(f=>f.NpmLocation!=ReleaseCatalog.NativeModule).ToArray() };
                    decision+=" Share Codex "+cli.Version+" through a process-only CODEX_PATH.";
                    edges=[..edges,ToolId.Codex];
                }
                else decision+=" Include the adapter's own Codex "+release.SuppliedCodex+" dependency.";
            }
            if(nodeConflict)decision+=" The existing runtime is incompatible with this package.";
            if(release.Format==PackageFormat.RustComponents)
                decision+=" Includes rustc, host standard library, Cargo, Rustfmt and Clippy. Building Windows executables also needs an MSVC linker and Windows SDK.";
            if(id==ToolId.Android)
                decision+=" This installs the Android CLI. Review SDK packages separately in Development. Review Google's SDK terms before proceeding at https://developer.android.com/studio/terms";
            if(id is ToolId.Java or ToolId.Gradle or ToolId.Kotlin && index.Location.Any(c=>c>127))
                decision+=" Some JVMs cannot use this folder's characters. If verification fails, "+JvmPath.LocationHelp;
            list.Add(new(id,role,present,release,edges,decision,useCli));
            predicted[id]=new(id,Health.Verified,release.Version,Owner:Ownership.CogManaged,Source:"Planned");
            void Include(ToolId tool,string? version)
            {
                if(!string.IsNullOrEmpty(version) && index.Selected(tool)==null)
                    predicted[tool]=new(tool,Health.Verified,version,Owner:Ownership.CogManaged,Source:"Included");
            }
            if(id==ToolId.Node){Include(ToolId.Npm,release.BundledNpm);Include(ToolId.Npx,release.BundledNpm);}
            if(id==ToolId.Npm)Include(ToolId.Npx,release.Version);
            if(id==ToolId.Rust)Include(ToolId.Cargo,release.Version);
            if(id==ToolId.Flutter)Include(ToolId.Dart,release.BundledDart);
        }
        return new(request,index.Revision,[..list],index.Location);
    }
}
