using Cog;
using System.Text.Json;

internal static partial class Program
{
    static async Task RealInstallation(string cache,bool remove,CancellationToken cancel)
    {
        var store=new InstallStore(cache:cache);
        var transport=new PackageTransport();
        var planner=new InstallPlanner(new ReleaseCatalog(transport));
        var engine=new InstallEngine(store,transport);
        var progress=new ConsoleProgress();
        var catalog=new Dictionary<ToolId,ToolStatus>();
        var clean=new InstallRequest(Tools.Essentials);
        // No real PATH or developer registry is consulted by the dependency solver.
        // This is a reduced-environment package test, not a clean Windows VM.
        Environment.SetEnvironmentVariable("PATH",Environment.SystemDirectory);
        Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(store.Root,"isolated"));
        foreach(var name in new[]{"NODE_PATH","NPM_CONFIG_PREFIX","CODEX_PATH","CODEX_API_KEY","OPENAI_API_KEY","GH_TOKEN"})
            Environment.SetEnvironmentVariable(name,null);
        LocalData.SelectPrivateTools();
        var empty=await SetupInspection.Read(store,new Settings(),Tools.Standard,false,cancel);
        Check(Tools.Standard.All(t=>empty.Tools[t].Status==Health.Missing) && WindowsPackages.Manager==null,
            "Private-only inventory starts with no command-line tools or package manager");
        var plan=await planner.Plan(clean,store.Load(),catalog,cancel);
        Check(plan.Allowed && plan.Changes.Select(e=>e.Id).SequenceEqual([ToolId.Codex,ToolId.Node,ToolId.Acp]),"Clean graph uses standalone CLI, Node with npm/npx and adapter");
        var result=await engine.Execute(plan,progress,cancel);
        Check(result.Status==InstallStage.Completed,result.Message);
        var index=store.Load();
        foreach(var item in index.Versions)
        {
            await engine.VerifyReceipt(item,index,cancel);
            Check(item.Capabilities.Length>0,"Verified receipt and runtime "+item.Id+" "+item.Version);
            catalog[item.Id]=new(item.Id,Health.Verified,item.Version,item.FullName,Ownership.CogManaged);
        }
        Check(Discovery.NodePath()==index.Executable(ToolId.Node) && Discovery.QuickCandidates().First().Path==index.Executable(ToolId.Codex),
            "Private CLI and Node are discoverable without a PATH edit");
        var idle=await planner.Plan(clean,index,catalog,cancel);
        Check(idle.Changes.Length==0 && (await engine.Execute(idle,null,cancel)).Completed==0,"Repeated complete setup makes no changes");
        var adapter=index.Selected(ToolId.Acp)!;
        var endpoint=new AcpEndpoint(adapter.FullName,Discovery.NodePath(),null);
        foreach(var version in new[]{"0.177.4","0.178.0"})
        {
            string path=version=="0.177.4"?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"npm","codex.cmd"):
                index.Executable(ToolId.Codex)!;
            var test=await AcpProtocol.Test(endpoint with {Codex=path},cancel);
            Check(test.CodexVersion==version && test.Protocol==1 && test.Capabilities.Contains("session/list"),"ACP initialize and negotiation with explicit "+version);
        }
        var v2=await AcpProtocol.Test(endpoint,cancel,2);
        Check(v2.Protocol==2,"Bundled Codex ACP v2 negotiation");
        var verifier=await SetupInspection.Read(store,new Settings(),Tools.Standard,true,cancel);
        foreach(var id in new[]{ToolId.Codex,ToolId.Acp,ToolId.Node,ToolId.Npm,ToolId.Npx})
            Check(verifier.Tools[id].Working,"Real installation discovery "+id+" "+verifier.Tools[id].Detail.Split('\n')[0]);
        var node=index.Selected(ToolId.Node)!;
        var cli=index.Selected(ToolId.Codex)!;
        var development=new DevelopmentDiscovery(store.Root);
        var request=new ScanRequest(ScanMode.Standard,Path.Combine(store.Root,"isolated"));
        var observed=development.Commit(await development.Discover(request,null,cancel));
        var lab=new VerificationLab(observed);
        var registry=new DevelopmentRegistry(store.Root);
        foreach(string name in new[]{"node","codex","codex-acp","npm","npx"})
        {
            var item=observed.Select(name);
            Check(item is {ActiveAllowed:true,Owner:Ownership.CogManaged,Preferred:true},"Installation Center supplied a valid "+name+" identity to Development");
            var test=await lab.Verify(item!,true,null,cancel);
            registry.ApplyEvidence(observed,test);
            Check(test.Condition==ToolCondition.Verified,"Private-only "+name+" verification. "+test.Outcome);
        }
        registry.Save(observed,"Private installation checks");
        var repeated=development.Commit(await development.Discover(request,null,cancel));
        Check(repeated.Instruments.Count(i=>i.Condition==ToolCondition.Verified)==5,"Repeat scan retained the five independent verification results");
        var goal=EnvironmentRecipe.BuiltIns.Single(r=>r.Id=="web");
        var scope=await new ToolActivation(repeated).Resolve(DevelopmentResolver.Choose(DevelopmentResolver.Resolve(repeated,goal.Requires),goal),cancel);
        Check((await scope.Test(cancel)).All(m=>m.StartsWith("Resolved")),"Web tools resolve from the selected profile without global PATH registration");
        foreach(var receipt in index.Versions)
            Check(receipt.TreeHash==await InstallFiles.Fingerprint(receipt.Directory,cancel),
                "Development checks leave the full "+receipt.Id+" installation fingerprint unchanged");
        var selected=new Settings{CodexPath=cli.FullName};
        var (ready,help)=await Discovery.Verify(Discovery.Classify(cli.FullName,"Managed")!,selected,cancel,automatic:true);
        var capabilities=await new CapabilityEngine(store.Root).Inspect(selected,ready,help,false,cancel);
        Check(capabilities.Has("resume") && capabilities.Has("fork"),"Private CLI exposed its verified session controls");
        var secondary=await planner.Plan(new([ToolId.Codex],Versions:new Dictionary<ToolId,string>{{ToolId.Codex,"0.177.4"}},Source:SourceKind.Npm),
            index,verifier.Tools,cancel);
        var outcome=await engine.Execute(secondary,progress,cancel);
        Check(outcome.Status==InstallStage.Completed,"Side-by-side npm launcher installed and verified. "+outcome.Message);
        index=store.Load();
        Check(index.Selected(ToolId.Codex)!.Version=="0.177.4","Selected private npm 0.177.4");
        await engine.Restore(cli.Key,cancel);
        index=store.Load();
        Check(index.Selected(ToolId.Codex)!.Key==cli.Key,"Restore reverified and reactivated the native release");
        var npmVersion=index.Previous(ToolId.Codex).Single();
        var alternatives=development.Commit(await development.Discover(request,null,cancel));
        var npmCli=alternatives.Instruments.Single(t=>t.Path==npmVersion.FullName);
        var platform=await new ToolActivation(alternatives).Prepare([npmCli,alternatives.Select("node")!],cancel);
        var projectBinding=await DevelopmentLaunch.Bind(platform,selected,new(store.Root),cancel);
        Check(projectBinding!=null && await projectBinding.IsCurrent(platform,selected,cancel) &&
            projectBinding.Capabilities.Version=="0.177.4" && projectBinding.Capabilities.Has("resume"),
            "Project-specific CLI validated with its own supported features");
        var projectSelection=DevelopmentLaunch.ForLaunch(selected,platform);
        var launch=LaunchPlan.Create(projectSelection,projectBinding!.Capabilities,new()).WithEnvironment(platform);
        launch.RecheckPrograms();
        Check(launch.Start.FileName==node.FullName && launch.Start.ArgumentList.Contains(npmVersion.FullName) &&
            launch.CopyCommand.Contains(npmVersion.FullName) && selected.CodexPath==cli.FullName &&
            store.Load().Selected(ToolId.Codex)!.Key==cli.Key,"Exact project launcher and Node paths leave the standard CLI unchanged");
        // A separate interpreter can be holding a package even when no native
        // process image is loaded from that folder. Wait for EOF on our own pipe.
        var idleHost=Processes.StartInfo(node.FullName,"-e","process.stdin.resume()","--",npmVersion.FullName);
        idleHost.WorkingDirectory=store.Root;
        idleHost.RedirectStandardInput=true;
        using(var host=System.Diagnostics.Process.Start(idleHost)!)
        {
            try
            {
                await MustFail<InvalidOperationException>(()=>engine.Remove(npmVersion.Key,cancel),"Running script blocks removal through its external interpreter");
                Check(!host.HasExited && File.Exists(npmVersion.FullName),"Removal did not interrupt the interpreter");
            }
            finally{host.StandardInput.Close();await host.WaitForExitAsync(cancel);}
        }
        await engine.Remove(npmVersion.Key,cancel);
        Check(!Directory.Exists(npmVersion.Directory) && File.Exists(cli.FullName),"Removed just the selected inactive version");
        var existingCli=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"npm","codex.cmd");
        var shared=new Dictionary<ToolId,ToolStatus>(verifier.Tools)
        {
            [ToolId.Codex]=new(ToolId.Codex,Health.Verified,"0.177.4",existingCli,Ownership.PackageManager),
            [ToolId.Acp]=new(ToolId.Acp,Health.Damaged)
        };
        var repair=await planner.Plan(new([ToolId.Acp],PlanAction.Repair),store.Load(),shared,cancel);
        Check(repair.Changes.Single().ExternalCodex==existingCli && !repair.Changes.Single().Release!.Files.Any(f=>f.Name.EndsWith("win32-x64")),
            "Compatible external Codex allows omission of duplicate native dependency");
        var repaired=await engine.Execute(repair,progress,cancel);
        Check(repaired.Status==InstallStage.Completed,"Real ACP repair with shared official CLI. "+repaired.Message);
        var repairedAcp=store.Load().Selected(ToolId.Acp)!;
        Check(!Directory.Exists(Path.Combine(repairedAcp.Directory,"node_modules","@openai","codex-win32-x64")),"No duplicate native package");
        await engine.Restore(adapter.Key,cancel);
        Check(store.Load().Selected(ToolId.Acp)!.Key==adapter.Key,"Restored prior working adapter with its matching CLI");
        store.Change(i=>i.Active.Remove(ToolId.Node));
        var missingRuntime=await SetupInspection.Read(store,new Settings(),[ToolId.Acp,ToolId.Codex],false,cancel);
        Check(missingRuntime.Tools[ToolId.Acp].MissingRuntime==ToolId.Node && missingRuntime.Tools[ToolId.Codex].Working,
            "Missing Node degrades only the dependent adapter, leaving native Codex ready");
        var dependencyPlan=await planner.Plan(new([ToolId.Acp],PlanAction.Repair),store.Load(),missingRuntime.Tools,cancel);
        Check(dependencyPlan.Allowed && dependencyPlan.Changes is [{Id:ToolId.Node}],
            "Repair targets only the missing runtime even though npm is also unavailable");
        await engine.Restore(node.Key,cancel);
        var restoredAdapter=await SetupInspection.Read(store,new Settings(),[ToolId.Acp],true,cancel);
        Check(restoredAdapter.Tools[ToolId.Acp].Working && store.Load().Selected(ToolId.Acp)?.Key==adapter.Key,
            "Reactivating the saved runtime restores ACP without touching its package");
        var custom=await planner.Plan(new([ToolId.Npm,ToolId.Ninja],Versions:new Dictionary<ToolId,string>{{ToolId.Npm,"12.2.3"}}),
            store.Load(),verifier.Tools,cancel);
        var extra=await engine.Execute(custom,progress,cancel);
        Check(extra.Status==InstallStage.Completed,"Independent npm update and optional Ninja. "+extra.Message);
        var ninja=store.Load().Selected(ToolId.Ninja)!;
        File.Delete(ninja.FullName);
        var damaged=await SetupInspection.Read(store,new Settings(),[ToolId.Ninja],true,cancel);
        Check(damaged.Tools[ToolId.Ninja].Status==Health.Damaged,"Identified missing private file");
        var fix=await planner.Plan(new([ToolId.Ninja],PlanAction.Repair),store.Load(),damaged.Tools,cancel);
        Check((await engine.Execute(fix,progress,cancel)).Status==InstallStage.Completed && File.Exists(store.Load().Executable(ToolId.Ninja)),
            "Selective repair recovered the missing utility");
        Check(store.Load().Selected(ToolId.Node)!.Key==node.Key && store.Load().Selected(ToolId.Codex)!.Key==cli.Key,
            "Healthy CLI and Node left in place");
        if(remove)
        {
            // Put back only the byte-identical file deliberately removed above.
            await MustFail<InvalidOperationException>(()=>engine.Remove(ninja.Key,cancel),
                "Removal preserves a modified private installation");
            string restored=store.Load().Executable(ToolId.Ninja)!;
            Check(ninja.Fingerprint==await InstallFiles.Hash(restored,cancel),"The repaired Ninja matches the original executable");
            File.Copy(restored,ninja.FullName,false);
            await VerifyRemoval(store,engine,Path.Combine(store.Root,"runtimes"),cancel);
        }
        Console.WriteLine("Completed isolated package tests.");
    }
    sealed class ConsoleProgress:IProgress<InstallProgress>
    {
        public void Report(InstallProgress v)
        {
            if(v.Stage is not (InstallStage.Downloading or InstallStage.Verifying))
                Console.WriteLine(v.Stage+" "+v.Id+" "+v.Message);
        }
    }
}
