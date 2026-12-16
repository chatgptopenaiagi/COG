using Cog;

internal static partial class Program
{
    static readonly ToolId[] LanguagePackages=[ToolId.Python,ToolId.Go,ToolId.Sqlite,ToolId.DotNet];
    static async Task LanguageArchives(bool download,CancellationToken cancel)
    {
        string cache=Path.Combine(Path.GetTempPath(),"COG-3-mission","qa-extras");
        var transport=new PackageTransport();
        var catalog=new ReleaseCatalog(transport);
        foreach(var id in LanguagePackages)
        {
            var release=await catalog.Resolve(id,"",SourceKind.Native,false,cancel);
            Check(release.Format==PackageFormat.Zip && release.Files.Length==1,id.Label()+" "+release.Version+" "+release.KnownBytes+" bytes");
            if(!download)continue;
            var file=release.Files.Single();
            string path=await transport.Download(id,file,cache,null,cancel);
            await PackageTransport.Verify(path,file,cancel);
            Check(File.Exists(path),id.Label()+" verified by "+file.Proof);
        }
    }

    // Download the genuine optional packages into a private, disposable per-run profile.
    // No WinGet, machine installers, global tools, registry changes or shared SDK repairs.
    static async Task OptionalInstallation(string[] args,CancellationToken cancel)
    {
        ToolId[] available=[ToolId.PowerShell,ToolId.Git,ToolId.GitHub,ToolId.Java,
            ToolId.Kotlin,ToolId.Gradle,ToolId.CMake,ToolId.Ninja,ToolId.Flutter,ToolId.Android,ToolId.Dart,ToolId.Rust,..LanguagePackages];
        ToolId[] selected=args.Contains("--only")
            ? [..args[Array.IndexOf(args,"--only")+1].Split(',').Select(s=>Enum.Parse<ToolId>(s,true))]
            : available.Where(t=>(t!=ToolId.Flutter || args.Contains("--flutter")) &&
                t is not (ToolId.Dart or ToolId.Android or ToolId.Rust) &&
                (!LanguagePackages.Contains(t) || args.Contains("--all-languages"))).ToArray();
        if(selected.Length==0 || selected.Any(s=>!available.Contains(s)))throw new ArgumentException("Only managed development packages are supported.");
        string cache=Path.Combine(Path.GetTempPath(),"COG-3-mission","qa-extras");
        var store=new InstallStore(cache:cache);
        var transport=new PackageTransport();
        var planner=new InstallPlanner(new ReleaseCatalog(transport));
        var engine=new InstallEngine(store,transport);
        var progress=new ConsoleProgress();
        DevelopmentTool[] compiler=[];
        if(args.Contains("--with-compiler"))
        {
            var scanRoot=Path.Combine(store.Root,"compiler-metadata");
            var locator=new DevelopmentDiscovery(scanRoot);
            var host=await locator.Discover(new(ScanMode.Standard,CodexDirectory.Effective),null,cancel);
            compiler=host.Instruments.Where(t=>t.ActiveAllowed && t.Id is "cl" or "link" or "vsenv" or "windows-sdk").ToArray();
            Check(compiler.Any(t=>t.Id=="cl"),"Existing verified MSVC is available for explicitly requested linkage tests");
        }
        Environment.SetEnvironmentVariable("PATH",Environment.SystemDirectory);
        Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(store.Root,"isolated"));
        foreach(var name in new[]{"NODE_PATH","NPM_CONFIG_PREFIX","CODEX_PATH","CODEX_API_KEY","OPENAI_API_KEY","GH_TOKEN","GITHUB_TOKEN",
            "JAVA_HOME","JDK_HOME","GRADLE_HOME","GRADLE_USER_HOME","KOTLIN_HOME","FLUTTER_ROOT","DART_SDK","ANDROID_HOME","ANDROID_SDK_ROOT"})
            Environment.SetEnvironmentVariable(name,null);
        LocalData.SelectPrivateTools();
        string location=Path.Combine(store.Root,"runtimes");
        if(args.Contains("--separate-location"))
        {
            string scratch=Directory.CreateTempSubdirectory("COG-optional-").FullName;
            location=Path.Combine(scratch,"COG-runtimes");
            LocalData.SecureDirectory(scratch);
            store.Change(state=>InstallStore.SwitchLocation(scratch,state));
            Check(store.Load().Location==Path.Combine(scratch,"COG-runtimes"),"Alternate runtime folder separate from Unicode profile");
        }
        var observed=await SetupInspection.Read(store,new Settings(),available,false,cancel);
        Check(available.All(t=>observed.Tools[t].Status==Health.Missing) && WindowsPackages.Manager==null,
            "No global packages in the private optional-tools discovery");
        var failures=new List<string>();
        foreach(var id in selected)
        {
            try
            {
                var index=store.Load();
                var request=new InstallRequest([id]);
                var plan=await planner.Plan(request,index,observed.Tools,cancel);
                Check(plan.Allowed && plan.Changes.All(c=>available.Contains(c.Id) &&
                    c.Release?.Format==(c.Id switch {ToolId.Android=>PackageFormat.Executable,ToolId.Rust=>PackageFormat.RustComponents,_=>PackageFormat.Zip})),
                    id.Label()+" plans only publisher archives");
                var run=await engine.Execute(plan,progress,cancel);
                Check(run.Status==InstallStage.Completed,id.Label()+" installation. "+run.Message);
                index=store.Load();
                var receipt=index.Selected(id)??throw new InvalidOperationException("No active receipt");
                var current=await SetupInspection.Read(store,new Settings(),[id],true,cancel);
                var status=current.Tools[id];
                Check(status.Working && status.Owner==Ownership.CogManaged && status.Version==receipt.Version,
                    id.Label()+" "+receipt.Version+" verified by re-reading and executing the installation. "+status.Detail);
                observed=await SetupInspection.Read(store,new Settings(),available,false,cancel);
                var repeat=await planner.Plan(request,index,observed.Tools,cancel);
                Check(repeat.Changes.Length==0,"No repeat installation for "+id.Label());
            }
            catch(Exception e) when(e is not OperationCanceledException)
            {
                failures.Add(id.Label());
                Console.WriteLine("CHECK FAILED "+id.Label()+" "+e.GetType().Name+" "+e.Message);
            }
        }
        Check(failures.Count==0,failures.Count==0?"Every selected private installation passed":
            "Pending optional installations "+string.Join(", ",failures));
        var development=new DevelopmentDiscovery(store.Root);
        var scan=new ScanRequest(ScanMode.Standard,Path.Combine(store.Root,"isolated"));
        var state=development.Commit(await development.Discover(scan,null,cancel));
        state.Instruments.AddRange(compiler);
        var lab=new VerificationLab(state);
        foreach(var id in selected)
        {
            string key=id switch{ToolId.GitHub=>"gh",ToolId.Rust=>"rustc",_=>id.ToString().ToLowerInvariant()};
            var choice=state.Select(key);
            Check(choice is {ActiveAllowed:true,Owner:Ownership.CogManaged,Preferred:true},
                "Private "+key+" is available in Development");
            bool functional=id is ToolId.Git or ToolId.Java or ToolId.Kotlin or ToolId.Gradle or ToolId.Dart ||
                id==ToolId.Rust && compiler.Length>0 || LanguagePackages.Contains(id);
            var test=await lab.Verify(choice!,functional,null,cancel);
            foreach(var command in test.Commands.Where(c=>!c.Passed))
                Console.WriteLine($"{id} workload stopped at {command.Check}, exit {command.ExitCode}.");
            Check(test.Commands.Length>0 && test.Commands.All(c=>c.Passed),key+" laboratory. "+test.Outcome);
            if(id==ToolId.Rust)
            {
                var cargo=state.Select("cargo");
                Check(cargo is {ActiveAllowed:true,Preferred:true,Owner:Ownership.CogManaged} &&
                    cargo.Root==choice!.Root && store.Load().Executable(ToolId.Cargo)==cargo.Path,
                    "Private rustc and Cargo refer to the same signed release");
                var companion=await lab.Verify(cargo!,functional,null,cancel);
                Check(companion.Condition==ToolCondition.Verified && (!functional ||
                    test.Level==VerificationLevel.Target && companion.Level==VerificationLevel.Target),
                    functional?"Private rustc and offline Cargo build, run and verify Windows executables":"Private Cargo runs without Rustup");
            }
            if(id==ToolId.Android)
            {
                var packages=await AndroidCatalog.Read(choice!,cancel);
                Check(packages.Select("sdkmanager","")?.Package=="cmdline-tools;latest" &&
                    packages.Select("platform","37")?.Version is "37.0" or "37" &&
                    packages.Select("android-cmake","3.22.1")?.Package=="cmake;3.22.1" &&
                    packages.Select("build-tools","")!=null && packages.Select("ndk","30.0.16248370")?.Id=="ndk",
                    "Live SDK catalog resolves stable packages and project pins without modifying any SDK");
            }
            if(id==ToolId.Python)
            {
                var pip=state.Select("pip");
                Check(pip is {ActiveAllowed:true,Preferred:true,Owner:Ownership.CogManaged} && pip.Root==choice!.Root,
                    "Private Python and pip refer to the same verified installation");
                var pipTest=await lab.Verify(pip!,true,null,cancel);
                Check(pipTest.Condition==ToolCondition.Verified && pipTest.Level==VerificationLevel.Execution,
                    "The private pip launcher succeeds independently");
            }
            if(id is ToolId.Python or ToolId.DotNet or ToolId.Go or ToolId.Sqlite)
            {
                string profile=id switch{ToolId.Sqlite=>"database",ToolId.DotNet=>"dotnet",_=>key};
                var recipe=EnvironmentRecipe.BuiltIns.Single(r=>r.Id==profile);
                var resolved=DevelopmentResolver.Resolve(state,recipe.Requires);
                var activation=await new ToolActivation(state).Resolve(DevelopmentResolver.Choose(resolved,recipe),cancel);
                Check((await activation.Test(cancel)).All(t=>t.StartsWith("Resolved")),profile+" goal reaches the private tools without inherited PATH");
                if(id==ToolId.DotNet)Check(activation.Variables["DOTNET_ROOT"]==Path.GetDirectoryName(choice!.Path),
                    "Private .NET host supplies the process runtime");
            }
            var installed=store.Load().Selected(id)!;
            Check(installed.TreeHash==await InstallFiles.Fingerprint(installed.Directory,cancel),
                "Development checks leave the full "+key+" installation fingerprint unchanged");
        }
        if(args.Contains("--verify-removal"))await VerifyRemoval(store,engine,location,cancel);
    }
}
