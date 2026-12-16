using Cog;
using System.Text.Json;

internal static partial class Program
{
    static async Task RealInstallation(string cache,CancellationToken cancel)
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
            Check(test.Protocol==1 && test.Capabilities.Contains("session/list"),"ACP initialize and negotiation with explicit "+version);
        }
        var v2=await AcpProtocol.Test(endpoint,cancel,2);
        Check(v2.Protocol==2,"Bundled Codex ACP v2 negotiation");
        var verifier=await SetupInspection.Read(store,new Settings(),Tools.Standard,true,cancel);
        foreach(var id in new[]{ToolId.Codex,ToolId.Acp,ToolId.Node,ToolId.Npm,ToolId.Npx})
            Check(verifier.Tools[id].Working,"Real installation discovery "+id+" "+verifier.Tools[id].Detail.Split('\n')[0]);
        var node=index.Selected(ToolId.Node)!;
        var cli=index.Selected(ToolId.Codex)!;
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
