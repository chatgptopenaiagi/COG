using Cog;
using System.Diagnostics;
using System.Text.Json;

internal static partial class Program
{
    static async Task Workstation(string profile,string[] args,CancellationToken cancel)
    {
        string? Value(string option)=>Array.IndexOf(args,option) is int index && index>=0?args[index+1]:null;
        var engine=new DevelopmentDiscovery(profile);
        var registry=new DevelopmentRegistry(profile);
        var scan=await engine.Discover(new(ScanMode.Standard,CodexDirectory.Effective,Environment.CurrentDirectory),null,cancel);
        var state=engine.Commit(scan);
        Console.WriteLine($"Scan measured {state.Instruments.Count} observations, {state.Instruments.Select(t=>t.Category).Distinct().Count()} categories, {scan.Visited} locations, {scan.Duration.TotalSeconds:F2}s");
        Check(registry.Load().Instruments.Count==scan.Instruments.Length && File.Exists(registry.Inventory),"Local inventory survived a protected store reload");
        bool reference=args.Contains("--workstation");
        if(reference)
        {
            var registered=state.Instruments.Where(t=>t.Evidence==EvidenceKind.RegisteredDigest).ToList();
            Check(registered.Any(t=>t.Id=="codex") && registered.Any(t=>t.Id=="powershell"),"Universal registry Codex and PowerShell fingerprints checked");
            Check(!scan.Notes.Any(n=>n.Contains("universal registry")),"Universal registry read to completion");
            if(registered.Any(r=>r.Id=="xampp"))
                Check(registered.Count(t=>t.Id=="php")>=2 && registered.Any(t=>t.Id=="mariadb-server") &&
                    registered.Any(t=>t.Id=="tomcat") && registered.Any(t=>t.Id=="apache"),
                    "Local web stack and separate PHP installations identified with registered digests");
            Check(state.Select("java","17") is {ActiveAllowed:true} && state.Select("java","21") is {ActiveAllowed:true} &&
                state.Instruments.Any(t=>t.Id=="java" && t.Variant.Contains("IDE")),"Multiple Java environments and IDE Java distinguished");
            Check(state.Instruments.Any(t=>t.Id=="ndk" && t.Version.StartsWith("28.") && t.Condition==ToolCondition.Incomplete) &&
                state.Select("ndk","30") is {ActiveAllowed:true},"Incomplete NDK 28 is independent of working NDK 30");
            Check(state.Instruments.Any(t=>t.Id=="system-image" && t.Version=="" && t.Limitation.Contains("reports 7") &&
                t.Limitation.Contains("reports 8")),"Android image metadata conflict recorded without inventing a version");
            Check(registered.Any(t=>t.Id=="cargo" && t.Variant.StartsWith("Rustup proxy")) &&
                state.Instruments.Any(t=>t.Id=="cargo" && t.Variant.StartsWith("Toolchain")),"Rustup proxy and active toolchain kept separately");
            Check(registered.Any(t=>t.Id=="clang++") && registered.Any(t=>t.Id=="clang"),"C and C++ NDK compiler identities remain distinct");
            Check(registered.Count(t=>t.Id=="python")>1 && registered.Count(t=>t.Id=="sqlite")>1,
                "Alternative Python and SQLite installations kept distinct");
            Check(state.Instruments.Any(t=>t.Id=="rust-target" && t.Variant.Contains("android")),"Installed Rust Android target discovered");
            Check(state.Instruments.Any(t=>t.Id=="android-cmake") && state.Instruments.Any(t=>t.Id=="cmake" && t.Variant.Contains("BuildTools")),
                "Android and Visual Studio CMake are separate");
            var project=ProjectAnalyzer.Analyze(Environment.CurrentDirectory,cancel);
            Check(project.Resolve(state).Any(r=>r.Requirement.Id=="dotnet-sdk" && r.Satisfied),"Current COG SDK roll-forward resolved from project metadata");
            string? before=Environment.GetEnvironmentVariable("JAVA_HOME"),path=Environment.GetEnvironmentVariable("PATH");
            foreach(string version in new[]{"17","21"})
            {
                var j=state.Select("java",version)!;
                var environment=await new ToolActivation(state).Prepare([state.Select("cl")!,state.Select("cargo")!,j],cancel);
                var tests=await environment.Test(cancel);
                Check(tests.Length>=3 && tests.All(s=>s.StartsWith("Resolved")) && environment.Variables["JAVA_HOME"]==j.Root,
                    "Fresh process resolves MSVC, Cargo and Java "+version);
            }
            Check(before==Environment.GetEnvironmentVariable("JAVA_HOME") && path==Environment.GetEnvironmentVariable("PATH"),
                "Scoped compiler and JVM selection did not modify the parent");
            var hardware=await HardwareOverview.Read(state,profile,cancel);
            Check(hardware.Cores>0 && hardware.Threads>=hardware.Cores && hardware.TotalMemory>0,"CPU, physical memory and logical processors measured");
            Check(hardware.Adapters.Any(a=>a.Status==43) && hardware.Adapters.Any(a=>a.DriverRead && a.DedicatedMiB>4096),
                "Windows Code 43 and working high-memory NVIDIA card reported independently");
            await GuidanceTest(profile,registry,state,cancel);
        }
        if(!args.Contains("--lab"))return;
        var requested=Value("--ids")?.Split(',')??[..VerificationLab.StandardWorkloads.Where(id=>id!="codex-acp"),"gcc"];
        var lab=new VerificationLab(state){IncludeRustAndroid=args.Contains("--rust-android")};
        var failures=new List<string>();
        var report=new List<object>();
        foreach(string id in requested)
        {
            var selected=state.Select(id);
            if(selected==null || !selected.ActiveAllowed)
            {
                Console.WriteLine("UNAVAILABLE "+id);
                failures.Add(id);continue;
            }
            var watch=Stopwatch.StartNew();
            var evidence=await lab.Verify(selected,true,null,cancel);
            var expected=selected.Definition.Test switch
            {
                Workload.Codex or Workload.Acp or Workload.Git or Workload.SQLite=>VerificationLevel.Execution,
                Workload.Python or Workload.Node or Workload.Kotlin or Workload.Gradle or Workload.Java=>VerificationLevel.Runtime,
                _=>VerificationLevel.Target
            };
            bool verified=evidence.Condition==ToolCondition.Verified && evidence.Level>=expected && evidence.Commands.Length>0 &&
                evidence.Commands.All(c=>c.Passed) && evidence.Commands.Any(c=>c.ExitCode==0);
            if(id=="rustc" && lab.IncludeRustAndroid && verified)
            {
                var triples=state.Instruments.Where(r=>r.Id=="rust-target" && r.Available && r.Variant is
                    "aarch64-linux-android" or "armv7-linux-androideabi" or "i686-linux-android" or "x86_64-linux-android")
                    .GroupBy(r=>r.Root).Select(g=>g.Select(r=>"Compile Rust for "+r.Variant).Distinct().Order().ToArray());
                string[] builds=evidence.Commands.Where(c=>c.Check.StartsWith("Compile Rust for "))
                    .Select(c=>c.Check).Order().ToArray();
                Check(builds.Length>0 && triples.Any(t=>t.SequenceEqual(builds)) &&
                    evidence.Commands.Count(c=>c.Check.StartsWith("ELF target "))==builds.Length &&
                    evidence.Commands.Count(c=>c.Check=="Exported function")==builds.Length &&
                    evidence.Targets.Length==1+builds.Length,"Rust cross-compiled for installed Android targets and verified every library");
            }
            registry.ApplyEvidence(state,evidence);
            registry.Save(state,"Functional verification of "+id);
            if(verified)Check(true,$"{id} • {evidence.Level} • {evidence.Commands.Length} checks • {string.Join(", ",evidence.Targets)}");
            else
            {
                Console.WriteLine("FAIL "+id+"  "+evidence.Outcome);
                foreach(var command in evidence.Commands.Where(c=>!c.Passed))
                    Console.WriteLine(command.Check+" exit "+command.ExitCode+" "+command.Stderr[..Math.Min(420,command.Stderr.Length)]);
                failures.Add(id);
            }
            report.Add(new{id,version=EngineeringTable.Version(evidence.Version==""?selected.Version:evidence.Version),
                elapsedMs=watch.ElapsedMilliseconds,level=evidence.Level.ToString(),status=evidence.Condition.ToString(),targets=evidence.Targets,
                checks=evidence.Commands.Select(c=>new{c.Check,c.Passed,c.ExitCode,c.Milliseconds})});
            if(Value("--matrix") is {} path)File.WriteAllText(path,JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        }
        var fresh=registry.Load();
        Check(fresh.Evidence.Count==report.Count,"Functional evidence and exit codes persisted");
        var again=await engine.Discover(new(ScanMode.Standard,CodexDirectory.Effective),null,cancel);
        Check(fresh.Evidence.Where(e=>e.Condition==ToolCondition.Verified).All(e=>
            again.Instruments.Any(r=>r.Key==e.ToolKey && r.Level==e.Level && r.Condition==ToolCondition.Verified)),
            "Fresh scan preserved matching execution and artifact evidence");
        Check(failures.Count==0,"All selected workloads passed. Unresolved "+string.Join(", ",failures));
    }
    static async Task GuidanceTest(string profile,DevelopmentRegistry registry,DevelopmentState state,CancellationToken cancel)
    {
        var settings=new Settings {CodexHome=Path.Combine(profile,"guidance-home"),WorkingDirectory=Path.Combine(profile,"guidance-project"),
            PowerShellPath=state.Select("powershell",">=7")!.Path,CodexPath=state.Select("codex")!.Path};
        Directory.CreateDirectory(settings.CodexHome);Directory.CreateDirectory(settings.WorkingDirectory);
        var (install,help)=await Discovery.Verify(Discovery.Classify(settings.CodexPath,"Test")!,settings,cancel);
        var capabilities=await new CapabilityEngine(profile).Inspect(settings,install,help,true,cancel);
        Check(install.Eligible && capabilities.Has("prompt preview"),"Selected CLI explicitly offers a local prompt preview");
        var guidance=new InfrastructureGuidance(profile);
        foreach(bool global in new[]{true,false})
        {
            string target=global?settings.CodexHome:settings.WorkingDirectory;
            string file=Path.Combine(target,"AGENTS.md");
            File.WriteAllText(file,"Keep this text.\r\n");
            var preview=guidance.Preview(target,["cargo","rustc","go"]);
            Check(preview.Changes && guidance.Apply(preview),"Selected instruction scope applied after preview");
            var first=File.GetLastWriteTimeUtc(file);
            var second=guidance.Preview(target,["rustc","go","cargo"]);
            Check(!second.Changes && !guidance.Apply(second) && File.GetLastWriteTimeUtc(file)==first,"Repeated instruction integration is a file-level no-op");
            Check(await InfrastructureGuidance.Verify(settings,capabilities,preview,global,cancel),
                "Fresh CLI rendered one "+(global?"global":"project")+" COG section without model execution");
            File.AppendAllText(file,"\r\nNew unrelated text.");
            guidance.Restore(guidance.RestorePreview(target));
            Check(File.ReadAllText(file)=="Keep this text.\r\n\r\nNew unrelated text.","Selective restore kept later edits");
        }
    }
}
