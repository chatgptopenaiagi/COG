using Cog;
using System.Text;
using System.Text.Json;

internal static partial class Program
{
    static void AndroidPlans(string profile)
    {
        var catalog=AndroidCatalog.Parse("""
              cmdline-tools/latest    24.0.0    Command line
              platforms/android-37.0  2.0.0     API
              platforms/android-37.1  1.0.0     API
              platforms/android-38-rc1  1.0.0   Preview
              build-tools/37.0.0      37.0.0    Build Tools
              build-tools/38.0.0-rc1  38.0.0-rc.1  Preview
              ndk/30.0.16248370       30.0.16248370   Stable
              ndk/31.0.17224122       31.0.17224122-rc.1   Preview
              cmake/3.22.1            3.22.1   CMake
              platform-tools          37.0.3   Platform tools
            """);
        Check(catalog.Select("ndk","")?.Version=="30.0.16248370" && catalog.Select("build-tools","")?.Version=="37.0.0" &&
            catalog.Select("platform","")?.Version=="37.1","Preview package IDs and numeric IDs with preview revisions are excluded");
        Check(catalog.Select("platform","37")?.Version=="37.0" && catalog.Select("android-cmake","3.22.0")==null,
            "Base Android API and incompatible CMake versions resolved conservatively");
        Check(ReleaseCatalog.AndroidVersion("## Version 1.1.99 (July 2026)\n## Version 1.1.100 (July 2026)\n## Version 1.1.101-beta (July 2026)")=="1.1.100",
            "Android full package selector is numeric and excludes previews");
        var state=new DevelopmentState();
        var goal=EnvironmentRecipe.BuiltIns.Single(r=>r.Id=="android");
        var missing=DevelopmentResolver.Resolve(state,goal.Requires);
        var first=DevelopmentRepair.Plan(state,missing,PlanAction.Install,profileRoot:profile);
        Check(first.Setup!=null && first.Setup.Selection.Order().SequenceEqual(new[]{ToolId.Java,ToolId.Android}.Order()) &&
            first.External.Length==0,"Android goal initially resolves private CLI and JDK without changing any SDK");
        state.Instruments.Add(new(){Id="android",Key="manager",Path=Path.Combine(profile,"android-cli.exe"),
            Evidence=EvidenceKind.ManagedDigest,Fingerprint=new string('a',64),Level=VerificationLevel.Execution,
            Condition=ToolCondition.Verified});
        var offer=DevelopmentRepair.Plan(state,missing,PlanAction.Install,profileRoot:profile);
        Check(offer.AndroidLookup=="manager" && offer.External.Length==0,"No SDK changes proposed before the catalog review");
        var next=DevelopmentRepair.Plan(state,missing,PlanAction.Install,catalog:catalog,profileRoot:profile);
        Check(next.External.Length==3 && next.External.All(r=>r.Folder==AndroidTools.PrivateSdk(profile) && r.JavaKey==null) &&
            !Directory.Exists(AndroidTools.PrivateSdk(profile)) && next.External.Single(r=>r.Id=="build-tools").Package=="build-tools;37.0.0",
            "First SDK has a private target, stable packages only, no duplicate requirement and no writes during planning");
        var blocked=DevelopmentRepair.Plan(state,missing,PlanAction.Install,Path.Combine(profile,"arbitrary"),catalog,profile);
        Check(blocked.External.Length==0 && blocked.Notes.Any(n=>n.Contains("recognized Android SDK")),
            "An unrecognized SDK target from project metadata receives no writes");
        var args=AndroidTools.InstallArguments(AndroidTools.PrivateSdk(profile),"ndk;30.0.16248370");
        Check(args.Contains("--no-metrics") && args.Contains("--no-downgrade") && args.Last()=="ndk/30.0.16248370",
            "Reviewed SDK request preserves the targeted package and installation scope");
    }

    static async Task DevelopmentFixtures(string profile,CancellationToken cancel)
    {
        string files=Path.Combine(profile,"programs & spaces ! Ě");
        string home=Path.Combine(profile,"isolated home");
        string scratch=Path.Combine(profile,"opaque project");
        Directory.CreateDirectory(home);
        Directory.CreateDirectory(scratch);
        string where=Path.Combine(Environment.SystemDirectory,"where.exe");
        string Put(string name,string? contents=null)
        {
            string path=Path.Combine(files,name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if(contents==null)File.Copy(where,path);else File.WriteAllText(path,contents);
            return path;
        }
        // PE copies supply file headers for metadata checks. Never run these as language tools.
        string py=Put(@"PythonA\python.exe"),pyb=Put(@"PythonB\python.exe");
        string longFile=Put(Path.Combine(new string('t',126),new string('友',95),"sqlite3.exe"));
        string cls=Put(@"cl\clang.exe"),cpp=Put(@"cl\clang++.exe");
        Put(@"broken\node.exe","broken");
        string marker=Path.Combine(profile,"should not exist");
        string batch=Put(@"untrusted\npm.cmd","@echo BAD > \""+marker+"\"");
        string java17=Put(@"jdk17\bin\java.exe");
        string java21=Put(@"IDE\jbr\bin\java.exe");
        Put(@"jdk17\release","JAVA_VERSION=\"17.0.17\"");
        Put(@"IDE\jbr\release","JAVA_VERSION=\"21.0.10\"");
        string other=Put(@"env\Scripts\python.exe");
        Put(@"env\pyvenv.cfg","include-system-site-packages=false");
        Put(@"Anaconda\conda-meta\history","");
        Put(@"Anaconda\python.exe");
        Put(@"CMake\bin\cmake.exe");
        Put(@"Android\Sdk\cmdline-tools\latest\bin\sdkmanager.bat","@echo BAD > \""+marker+"\"");
        string stub=Put(@"Android\Sdk\cmdline-tools\latest\bin\android.exe");
        Put(@"Android\Sdk\cmdline-tools\latest\source.properties","Pkg.Revision=24.0");
        Put(@"Android\Sdk\ndk\28.2.13676358\.installer\pending","");
        Put(@"Android\Sdk\ndk\30.0.16248370\toolchains\llvm\prebuilt\windows-x86_64\bin\clang.exe");
        Put(@"Android\Sdk\ndk\30.0.16248370\meta\abis.json","""{"arm64-v8a":{"llvm_triple":"aarch64-linux-android"}}""");
        Put(@"Android\Sdk\ndk\30.0.16248370\source.properties","Pkg.Revision=30.0.16248370");
        const string image=@"Android\Sdk\system-images\android-37.0\google_apis_playstore\x86_64\";
        Put(image+"system.img","");Put(image+"source.properties","Pkg.Revision=7");
        Put(image+"package.xml","<repo><localPackage><revision><major>8</major></revision></localPackage></repo>");
        string rustManager=Put(@"rust\bin\rustup.exe");
        string panel=Put(@"web\xampp-control.exe");
        string php=Put(@"web\php\php.exe"),otherPhp=Put(@"web\isolated\php.exe");
        string database=Put(@"web\mysql\bin\mysqld.exe");
        Put(@"web\mysql\bin\mariadb.exe");Put(@"web\mysql\bin\mariadb-admin.exe");
        string phpIndex=Put(@"web\phpMyAdmin\index.php","<?php exit;");
        string registryRoot=Directory.CreateDirectory(Path.Combine(home,"instruments")).FullName;
        var records=new List<object>();
        foreach(var (id,path) in new[]{("xampp-panel",panel),("xampp-php",php),("xampp-php86",otherPhp),
                                      ("xampp-mariadb",database),("xampp-phpmyadmin",phpIndex)})
            records.Add(new{id,executable_path=path,verified_version="1.0",executable_sha256=LauncherIdentity.Digest(path),
                known_alternative_installations=new object?[]{"not an executable",null,42,new{executable_path="invalid"}}});
        records.Insert(1,"not an object");
        string inventory=Path.Combine(registryRoot,"universal-development-infrastructure.json");
        File.WriteAllText(inventory,JsonSerializer.Serialize(new{schema_version=1,instruments=records}));
        string beforeInventory=LauncherIdentity.Digest(inventory);
        var stack=await new DevelopmentDiscovery(Path.Combine(profile,"local-stack")).Discover(new(ScanMode.Standard,home),null,cancel);
        Check(new[]{panel,php,otherPhp,database,phpIndex}.All(path=>stack.Instruments.Count(row=>row.Path==path &&
            row.Evidence==EvidenceKind.RegisteredDigest)==1) && !stack.Notes.Any(n=>n.Contains("universal registry")),
            "Mixed registry alternatives and malformed rows do not hide later file identities");
        Check(stack.Instruments.Single(r=>r.Path==database).Id=="mariadb-server" &&
            !ToolActivation.ShouldSelect(stack.Instruments.Single(r=>r.Path==panel)) &&
            !ToolActivation.ShouldSelect(stack.Instruments.Single(r=>r.Path==phpIndex)) && LauncherIdentity.Digest(inventory)==beforeInventory,
            "MariaDB alias identified. Server control panels and PHP pages remain passive");
        string outside=Path.Combine(scratch,"python.exe");File.Copy(where,outside);
        bool hasLinks=false;
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(files,"cycle"),files);
            Directory.CreateSymbolicLink(Path.Combine(files,"outside"),scratch);
            File.CreateSymbolicLink(Path.Combine(files,"python.exe"),outside);
            File.CreateSymbolicLink(Path.Combine(files,"rust","bin","cargo.exe"),rustManager);
            hasLinks=true;
        }
        catch(UnauthorizedAccessException){Console.WriteLine("SKIP Symbolic-link creation unavailable for this account.");}
        string root=Path.Combine(profile,"development");
        var registry=new DevelopmentRegistry(root);
        var scan=new DevelopmentDiscovery(root);
        Task<ScanResult> Custom(int depth=10)=>scan.Discover(new(ScanMode.Custom,home,Folder:files,Depth:depth),null,cancel);
        Check(registry.Load().Revision==0,"Inventory starts independently of external registries");
        var shallow=await Custom(1);
        Check(!shallow.Instruments.Any(r=>r.Path==longFile) && shallow.Instruments.Any(r=>r.Path==py),"Custom discovery obeys selected depth");
        var pair=await Task.WhenAll(Custom(),Custom());
        Check(pair[0].Instruments.Select(t=>t.Key).SequenceEqual(pair[1].Instruments.Select(t=>t.Key)),"Parallel scans return deterministic locations");
        var state=scan.Commit(pair[0]);
        await MustFail<InvalidOperationException>(()=>Task.Run(()=>scan.Commit(pair[1])),"Late scan cannot replace committed data");
        DevelopmentTool Tool(string file)=>state.Instruments.Single(r=>r.Path==file);
        Check(longFile.Length>260 && Tool(longFile).Id=="sqlite","Long Unicode path discovery");
        Check(Tool(cls).Id=="clang" && Tool(cpp).Id=="clang++","Exact Clang and Clang++ identity");
        Check(Tool(other).Variant=="Virtual environment" && state.Instruments.Any(r=>r.Id=="python" && r.Variant=="Conda"),"Virtual, Conda and ordinary Python variants remain distinct");
        Check(state.Instruments.Single(r=>r.Id=="node").Condition==ToolCondition.Damaged,"Malformed PE is damaged");
        var untrusted=Tool(batch);
        var withheld=await new VerificationLab(state).Verify(untrusted,true,null,cancel);
        Check(!untrusted.ActiveAllowed && withheld.Condition==ToolCondition.ExternalLimitation && !File.Exists(marker),
            "A matching wrapper name does not authorize execution");
        string fake=Put(@"untrusted\codex.cmd","@echo BAD > \""+marker+"\"");
        string fakeNode=Put(@"untrusted\node.exe");
        Check(!LauncherIdentity.CanProbe(ToolId.Node,fakeNode) && !LauncherIdentity.CanProbe(ToolId.Npm,batch),
            "An unrelated Windows publisher and unattested scripts cannot qualify as Node or npm");
        string? inherited=Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH",Path.GetDirectoryName(batch)+";"+Environment.SystemDirectory);
            var captured=Discovery.QuickCandidates("",home).First(t=>t.Path==fake);
            var blocked=await Discovery.Verify(captured,new Settings{CodexHome=home},cancel,automatic:true);
            Check(!blocked.Install.Eligible && !File.Exists(marker) && !LauncherIdentity.CanProbe(ToolId.Codex,fake),
                "Startup refuses to probe a look-alike Codex script from PATH");
            Check(Discovery.NodePath()!=fakeNode && Discovery.NpmPath()!=batch,"Untrusted PATH entries excluded from npm discovery");
            var store=new InstallStore(profile);
            string hash=LauncherIdentity.Digest(fake);
            store.Change(index=>LauncherIdentity.ReviewFile(index,ToolId.Codex,fake,hash,true));
            Check(LauncherIdentity.CanProbe(ToolId.Codex,fake),"Explicit review authorizes a particular digest");
            File.AppendAllText(fake,"\r\n");
            Check(!LauncherIdentity.CanProbe(ToolId.Codex,fake),"File changes revoke a path approval");
            var snapshot=await SetupInspection.Read(store,new Settings{CodexHome=home},[ToolId.Codex],false,cancel);
            Check(snapshot.Tools[ToolId.Codex].Status==Health.Untested && !File.Exists(marker),
                "First-start wizard reports an altered launcher without executing it");
            var plan=await new InstallPlanner(new FakeCatalog()).Plan(new([ToolId.Codex]),store.Load(),snapshot.Tools,cancel);
            Check(!plan.Allowed && plan.Changes.Length==0,"Unreviewed locations do not trigger duplicate automatic installation");
            store.Change(index=>index.External.Remove(ToolId.Codex));
        }
        finally{Environment.SetEnvironmentVariable("PATH",inherited);}
        if(hasLinks)
            Check(state.Instruments.All(r=>!r.Path.Contains(@"\cycle\") && !r.Path.Contains(@"\outside\") && r.Path!=Path.Combine(files,"python.exe")),
                "Junction-style traversal, file symlinks and cycles excluded");
        var ndks=state.Instruments.Where(r=>r.Id=="ndk").ToArray();
        Check(ndks.Length==2 && ndks.Single(i=>i.Version.StartsWith("28")).Condition==ToolCondition.Incomplete &&
            ndks.Single(i=>i.Version.StartsWith("30")).Available,"Incomplete Android NDK 28 is separate from NDK 30 metadata");
        var systemImage=state.Instruments.Single(r=>r.Id=="system-image");
        Check(systemImage.Condition==ToolCondition.Incomplete && systemImage.Version=="" && systemImage.Limitation.Contains("7") &&
            systemImage.Limitation.Contains("8"),"Conflicting system image metadata retains both revisions and no inferred version");
        Check(DevelopmentRepair.Package("system-image","",systemImage.Package)==systemImage.Package &&
            DevelopmentRepair.Package("ndk","28.2.13676358")=="ndk;28.2.13676358" &&
            DevelopmentRepair.Package("android-cmake","3.22.1")=="cmake;3.22.1","Android repair uses package-scoped selectors");
        Check(DevelopmentRepair.Package("ndk","../30;image")=="" && DevelopmentRepair.Package("system-image","","fake;package")=="",
            "Unsupported Android package names rejected");
        Check(Tool(stub).Condition==ToolCondition.Disabled && !Tool(stub).ActiveAllowed &&
            !LauncherIdentity.CanProbe(ToolId.Android,stub),"An Android downloader is not run during discovery");
        AndroidPlans(profile);
        var v17=Tool(java17);var v21=Tool(java21);
        Check(v21.Variant=="IDE bundled" && v17.Version=="17.0.17" && v21.Version=="21.0.10","Java release metadata and IDE JBR detected independently");
        Check(state.Select("java","17")?.Path==java17 && state.Select("java",">=21")?.Path==java21 &&
            state.Select("java",">=22")==null,"Java major and range constraints choose compatible versions");
        var precedence=DevelopmentDiscovery.Rank([Tool(py),Tool(pyb)],new Dictionary<string,int>
            {{Path.GetDirectoryName(py)!,3},{Path.GetDirectoryName(pyb)!,1}});
        Check(precedence.Single(r=>r.Path==py).Shadowed && !precedence.Single(r=>r.Path==pyb).Shadowed && precedence.All(r=>r.OnPath),
            "Windows PATH precedence distinguishes two Python locations");
        var modern=await DevelopmentIdentity.Approve(v21,cancel);
        var legacy=await DevelopmentIdentity.Approve(v17,cancel);
        var activation=new ToolActivation(state);
        string? pathBefore=Environment.GetEnvironmentVariable("PATH");
        string? javaBefore=Environment.GetEnvironmentVariable("JAVA_HOME");
        var env17=await activation.Prepare([legacy],cancel);
        var env21=await activation.Prepare([modern],cancel);
        var child=Processes.StartInfo(Processes.WindowsPowerShell,"-NoProfile","-NonInteractive","-Command",
            "[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false);(Get-Command -CommandType Application java.exe -ErrorAction Stop).Source");
        child.StandardOutputEncoding=Encoding.UTF8;
        child.WorkingDirectory=home;child.Environment["PATH"]=Environment.SystemDirectory;
        env17.Apply(child);
        var result=await Processes.Run(child,10,cancel);
        Check(result.ExitCode==0 && result.Output.Contains(java17) && !result.Output.Contains(java21),"Fresh child with a minimal PATH resolves the selected Java executable");
        Check(env17.Variables["JAVA_HOME"]!=env21.Variables["JAVA_HOME"] && Environment.GetEnvironmentVariable("PATH")==pathBefore &&
            Environment.GetEnvironmentVariable("JAVA_HOME")==javaBefore,"Child-only activation leaves both parent values alone");
        await MustFail<InvalidOperationException>(()=>activation.Prepare([legacy,modern],cancel),"Two different Java versions rejected in one scope");
        var selected=await activation.Prepare([await DevelopmentIdentity.Approve(Tool(other),cancel)],cancel);
        Check(selected.Variables["VIRTUAL_ENV"]==Path.Combine(files,"env"),"Virtual environment activation is local to the child");
        var staged=await DevelopmentIdentity.Approve(Tool(py),cancel);
        GoalReadiness PythonGoal(DevelopmentTool candidate)=>GoalReadiness.Measure([
            new(new("python"),candidate,candidate.Condition,""),
            new(new("uv",Optional:true),null,ToolCondition.Missing,"")]);
        var diagnostic=staged with{Condition=ToolCondition.Verified,Level=VerificationLevel.Execution,Capabilities=["Diagnostic"]};
        Check(PythonGoal(diagnostic) is {Required:1,Located:1,Tested:0,Complete:false},
            "A version diagnostic is insufficient for a goal with a runtime workload");
        var exercised=diagnostic with{Level=VerificationLevel.Runtime,Capabilities=[nameof(Workload.Python)]};
        Check(PythonGoal(exercised).Complete && PythonGoal(exercised with {Condition=ToolCondition.VerificationFailed}) is {Complete:false,Failed:1},
            "Goal readiness requires a successful workload and excludes missing optional tools");
        File.AppendAllText(py,"changed");
        await MustFail<InvalidOperationException>(()=>DevelopmentIdentity.Recheck(staged,cancel),"Changed executable invalidates the previously approved hash");
        var mixed=new[]{legacy with {Condition=ToolCondition.Verified,Level=VerificationLevel.Runtime,VerifiedInputs=new(){{modern.Key,"wrong-hash"}}},modern};
        DevelopmentDiscovery.InvalidateDependents(mixed);
        Check(mixed[0].Condition==ToolCondition.Untested && !mixed[0].VerifiedInputs.Any(),"Dependency drift retires a passing workload");
        var own=new ActivationChoice([legacy.Key]);
        state.Default=new([modern.Key]);state.Projects[scratch]=own;
        registry.Save(state,"save selections");
        var reopened=registry.Load();
        Check(DevelopmentResolver.Saved(reopened,scratch)?.Keys.Single()==legacy.Key && DevelopmentResolver.Saved(reopened,home)?.Keys.Single()==modern.Key,
            "Saved project choice overrides default after reopening");
        await ProjectFixtures(scratch,files,state,marker,cancel);
        await RegistryFixtures(registry,profile,state,legacy,modern,cancel);
        await MustFail<OperationCanceledException>(()=>scan.Discover(new(ScanMode.Standard,home),null,new CancellationToken(true)),
            "Cancelled discovery cannot commit an empty inventory");
        await MustFail<OperationCanceledException>(()=>new VerificationLab(state).Verify(legacy,true,null,new CancellationToken(true)),
            "Cancelled verification never launches a tool");
        Check(!File.Exists(marker),"Project and discovery scripts remained inert throughout the fixture");
    }

    static async Task ProjectFixtures(string project,string files,DevelopmentState state,string marker,CancellationToken cancel)
    {
        void Put(string name,string text)=>File.WriteAllText(Path.Combine(project,name),text);
        Put("pyproject.toml","requires-python = \">=3.10,<3.14\"");
        Put("package.json","""{"engines":{"node":">=20"},"packageManager":"pnpm@10.0.0","scripts":{"postinstall":"exit 13"}}""");
        Put("gradlew.bat","@echo BAD > \""+marker+"\"");
        Put("build.gradle.kts","""
            plugins { id("com.android.application") }
            java { toolchain { languageVersion = JavaLanguageVersion.of(17) } }
            android {
              compileSdk = 36
              ndkVersion = "28.2.13676358"
              externalNativeBuild { cmake { version = "3.22.1" } }
              ndk { abiFilters.add("arm64-v8a") }
            }
            """);
        Put("local.properties","sdk.dir="+Path.Combine(files,"Android","Sdk").Replace(@"\",@"\\"));
        Put("rust-toolchain.toml","[toolchain]\nchannel=\"stable\"\ncomponents=[\"rustfmt\",\"clippy\"]\ntargets=[\"x86_64-linux-android\"]");
        Put("global.json","""{"sdk":{"version":"10.0.100","rollForward":"latestPatch"}}""");
        Put("CMakeLists.txt","cmake_minimum_required(VERSION 3.22.0)");
        string script=Path.Combine(project,"gradlew.bat");
        string before=await InstallFiles.Hash(script,cancel);
        var report=ProjectAnalyzer.Analyze(project,cancel);
        string Version(string id)=>report.Requirements.First(t=>t.Id==id).Version;
        Check(Version("java")=="17" && Version("platform")=="36" && Version("ndk")=="28.2.13676358" &&
            Version("android-cmake")=="3.22.1" && Version("cmake")==">=3.22.0","Gradle and desktop CMake pins analyzed separately");
        Check(Version("pnpm")=="10.0.0" && Version("node")==">=20" && Version("python").Contains("3.10") &&
            Version("dotnet-sdk").Contains("10.0.100"),"Project language, runtime, SDK and package-manager constraints");
        Check(report.Architectures.Contains("x86_64-linux-android") && report.Architectures.Contains("arm64-v8a") &&
            report.Requirements.Any(r=>r.Id=="rustfmt"),"Rustup components and Android targets from project metadata");
        var read=report.Resolve(state);
        Check(read.Single(r=>r.Requirement.Id=="ndk").Condition==ToolCondition.Incomplete &&
            !read.Single(r=>r.Requirement.Id=="android-cmake").Satisfied && read.Any(r=>r.Requirement.Id=="gradle-wrapper"),
            "Incomplete NDK is assigned only to projects that need it");
        Check(!File.Exists(marker) && await InstallFiles.Hash(script,cancel)==before,"Gradle Wrapper discovery does not execute or edit the script");
        Put(".java-version","21");
        Check(ProjectAnalyzer.Analyze(project,cancel).Notes.Any(n=>n.Contains("version conflict")),"Competing project JDK requirements reported");
        Put("package.json","{");
        Check(ProjectAnalyzer.Analyze(project,cancel).Notes.Any(n=>n.Contains("package.json")),"Unparseable marker recorded independently");
        var known=EnvironmentRecipe.BuiltIns;
        foreach(var recipe in known)recipe.Validate();
        Check(known.Select(p=>p.Id).Distinct().Count()==known.Count,"Every built-in profile uses unique IDs and known requirements");
        var custom=new EnvironmentRecipe("work","Secret project labels",EnvironmentRecipe.Parse("java 17\n?python >=3.12"),project,HostMode.CommandPrompt,true,false);
        string exchange=Path.Combine(project,"exports.json");
        File.WriteAllBytes(exchange,custom.Export());
        var imported=EnvironmentRecipe.Import(exchange);
        Check(imported.Project=="" && imported.Requires.SequenceEqual(custom.Requires) && imported.Id!=custom.Id &&
            imported.Terminal==HostMode.CommandPrompt && !File.ReadAllText(exchange).Contains("Secret project"),"Portable profiles preserve constraints and omit local project identity");
        File.WriteAllText(exchange,"""{"schema":1,"requires":[],"Script":"run"}""");
        await MustFail<JsonException>(()=>Task.Run(()=>EnvironmentRecipe.Import(exchange)),"Portable profiles reject unrecognized commands");
        var repair=DevelopmentRepair.Plan(state,[new(new("java","17"),state.Select("java","17"),ToolCondition.Available,"")],PlanAction.Repair);
        Check(!repair.HasWork,"Repair plan leaves matching working installations in place");
        var missing=DevelopmentRepair.Plan(state,DevelopmentResolver.Resolve(state,[new("node",">=20")]),PlanAction.Install);
        Check(missing.Setup?.Constraints?.GetValueOrDefault(ToolId.Node)==">=20","Project installation constraints travel to the shared planner");
        var guidance=new InfrastructureGuidance(Path.Combine(Path.GetDirectoryName(project)!,"development"));
        Put("AGENTS.md","Original\n");Put("AGENTS.override.md","Alternate");
        var changed=guidance.Preview(project,["java","python"]);
        Check(changed.Warning.Contains("override"),"Codex instruction preview flags higher precedence files");
        Put("AGENTS.md","Another writer");
        await MustFail<InvalidOperationException>(()=>Task.Run(()=>guidance.Apply(changed)),"Managed instructions refuse to overwrite a concurrent edit");
        var current=guidance.Preview(project,["java","python"]);
        Check(guidance.Apply(current) && !guidance.Apply(guidance.Preview(project,["java","python"])),"Repeating a managed section is a no-op");
        File.AppendAllText(Path.Combine(project,"AGENTS.md"),"\nLater text\n");
        guidance.Restore(guidance.RestorePreview(project));
        string restored=File.ReadAllText(Path.Combine(project,"AGENTS.md"));
        Check(restored.Contains("Another writer") && restored.Contains("Later text") && !restored.Contains("BEGIN COG"),"Guidance recovery preserves surrounding edits");
    }
    static async Task RegistryFixtures(DevelopmentRegistry registry,string profile,DevelopmentState state,
        DevelopmentTool legacy,DevelopmentTool modern,CancellationToken cancel)
    {
        string file=Path.Combine(profile,"exchange.json");
        File.WriteAllBytes(file,registry.Export([legacy,modern]));
        var rows=DevelopmentRegistry.ReadExchange(file);
        Check(rows.Length==2 && rows.All(r=>!r.Available && !r.ActiveAllowed && r.Version==""),"Imports are untrusted location hints");
        File.WriteAllBytes(file,registry.Export([legacy,legacy]));
        await MustFail<InvalidDataException>(()=>Task.Run(()=>DevelopmentRegistry.ReadExchange(file)),"Duplicate current-schema entries rejected");
        File.WriteAllText(file,"""{"schema_version":99}""");
        await MustFail<InvalidDataException>(()=>Task.Run(()=>DevelopmentRegistry.ReadExchange(file)),"Unknown registry versions fail safely");
        var old=new{id="java21",executable_path=modern.Path,verified_version="999.9",executable_sha256=new string('a',64)};
        var legacyBytes=JsonSerializer.SerializeToUtf8Bytes(new{schema_version=1,instruments=new[]{old,old,old with {id="node"}}});
        File.WriteAllBytes(file,legacyBytes);
        var migrated=DevelopmentRegistry.ReadExchange(file);
        Check(migrated.Length==1 && migrated[0].Id=="java" && !migrated[0].ActiveAllowed && migrated[0].Version=="",
            "Legacy schema migrates duplicates without inheriting verification or unrelated mappings");
        string legacyProfile=Path.Combine(profile,"old");
        var v1=new DevelopmentRegistry(legacyProfile);
        Directory.CreateDirectory(v1.Folder);
        File.WriteAllBytes(Path.Combine(v1.Folder,"state.dpapi"),Dpapi.Protect(legacyBytes));
        var loaded=v1.Load();
        v1.Save(loaded,"Migration");
        Check(v1.Load().Schema==2 && v1.Load().Revision==1 && v1.Preview(v1.Copies().Single()).Instruments.Count==1,"Protected legacy migration retains a verified copy");
        var another=registry.Load();
        registry.Save(state,"Changed first");
        await MustFail<InvalidOperationException>(()=>Task.Run(()=>registry.Save(another,"Lost update")),"Concurrent settings change rejected");
        string backup=registry.Copies().First();
        var saved=registry.Preview(backup);
        registry.Restore(backup,state.Revision,[legacy.Key],false);
        var after=registry.Load();
        Check(!after.Find(legacy.Key)!.ActiveAllowed && after.Projects.Count==1 && after.Find(modern.Key)!=null,"Selected tool restore retains other locations and project settings");
        File.WriteAllText(backup+".sha256","bad");
        await MustFail<InvalidDataException>(()=>Task.Run(()=>registry.Preview(backup)),"Damaged backup digest refused");
        backup=registry.Copies().First();
        saved=registry.Preview(backup);
        string privateState=Path.Combine(registry.Folder,"state.dpapi");
        File.WriteAllText(privateState,"damaged one");
        string damaged=registry.DamagedFingerprint()!;
        File.WriteAllText(privateState,"damaged two");
        await MustFail<InvalidOperationException>(()=>Task.Run(()=>registry.RecoverDamaged(backup,damaged,DevelopmentRegistry.Fingerprint(saved))),
            "Changed unreadable inventory must be previewed again");
        registry.RecoverDamaged(backup,registry.DamagedFingerprint()!,DevelopmentRegistry.Fingerprint(saved));
        Check(registry.DamagedFingerprint()==null && registry.Load().Instruments.Count==saved.Instruments.Count &&
            registry.Load().Instruments.All(t=>!t.ActiveAllowed) && Directory.GetFiles(Path.GetDirectoryName(backup)!,"unreadable-*.bin").Length==1,
            "Damaged registry preserved and recovered offline with untrusted selections");
        var GPU=new HardwareReport("private.host",6,12,"x64",4096,1024,10000,true,true,
            [new("AMD private.host","AMD","private.host",43),new("NVIDIA private.host","NVIDIA","driver",0,6144,3400,"8.6",true)],[],DateTimeOffset.UtcNow);
        Check(GPU.Summary(state).Contains("43") && GPU.Summary(state).Contains("NVIDIA driver responding"),"Windows Code 43 does not mask an independent driver result");
        const string privateToken="fixture-private-value";
        var sample=modern with {Source=privateToken,Variant=privateToken,Limitation=privateToken,Version="21.0-"+privateToken,
            Update=privateToken,Architecture=privateToken,Architectures=[privateToken],Root=profile};
        var table=DevelopmentReports.Create(state,[sample],GPU,true);
        foreach(var format in new[]{".csv",".txt",".json",".md",".html"})
        {
            string body=table.Render(format);
            Check(body.Contains("Java runtime") && body.Contains("[hidden]") && !body.Contains("private.host") &&
                !body.Contains(privateToken) && !body.Contains(Path.GetFileName(profile)),"Public "+format+" report omits local metadata and free text");
        }
        Check(DevelopmentReports.Create(state,[sample],null,false).Render(".txt").Contains(profile),"Private matrix explicitly includes selected local paths");
        Check(!EvidenceText.Clean("line\nAuthorization: Bearer "+privateToken+"\ntoken="+privateToken).Contains(privateToken),
            "Command evidence with sensitive fields is withheld");
        Check(DevelopmentReports.Providers().Rows.Length==DevelopmentCatalog.Items.Count,"Provider report lists every compiled definition");
        Check(DevelopmentCatalog.Items.Values.All(tool=>Uri.TryCreate(tool.Docs,UriKind.Absolute,out var page) &&
            page.Scheme=="https" && !page.IsLoopback && page.IsDefaultPort && page.UserInfo.Length==0),
            "Provider documentation uses public HTTPS addresses without credentials");
        Check(DevelopmentCatalog.Get("sqlcmd").Docs.EndsWith("/sql/tools/sqlcmd/sqlcmd-utility",StringComparison.Ordinal),
            "SQL command help points to the specific utility guide");
        cancel.ThrowIfCancellationRequested();
    }
}
