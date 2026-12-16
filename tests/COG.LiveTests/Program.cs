using Cog;
using Cog.LiveTests;
using System.Text;
using System.Text.Json;

if(args.Length<2)
{
    Console.Error.WriteLine("COG.LiveTests REPORT SELECTED_CODEX [OTHER_CODEX ...]");
    return 2;
}
var reports=new List<object>();
var output=Path.GetFullPath(args[0]);
var destination=Directory.CreateTempSubdirectory("COG-live-");
var project=destination.CreateSubdirectory("Project space Zürich 空").FullName;
using var runtime=new CancellationTokenSource(TimeSpan.FromMinutes(8));
var token=runtime.Token;
var engine=new CapabilityEngine(destination.FullName);
foreach(string path in args.Skip(1))
{
    var checks=new List<string>();
    void Check(bool success,string name)
    {
        if(!success)throw new InvalidDataException(name);
        Console.WriteLine("PASS  "+name);
        checks.Add(name);
    }
    var candidate=Discovery.Classify(Path.GetFullPath(path),"Isolated validation")??throw new InvalidDataException("Missing launcher");
    var s=new Settings { CodexPath=candidate.Path,WorkingDirectory=project,
        CodexHome=destination.CreateSubdirectory(Guid.NewGuid().ToString("N")).FullName };
    var (install,help)=await Discovery.Verify(candidate,s,token);
    Check(install.Eligible,"Version and help identify Codex CLI "+install.Version);
    var set=await engine.Inspect(s,install,help,true,token);
    Check(engine.Cached(install,set.Identity)?.Version==install.Version,"Capability cache round trip");
    var plan=LaunchPlan.Create(s,set,LaunchPlan.Defaults(set));
    Check(plan.Start.WorkingDirectory==project && plan.Start.Environment["CODEX_HOME"]==s.CodexHome,"Isolated project and Codex home");
    var initial=await SessionInventory.List(s,set,null,token);
    Check(initial.Sessions.Length==0,"Empty inventory through the CLI stdio interface");
    if(candidate.Path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
    {
        var probe=Processes.Codex(s,false,"app-server","--listen","stdio://");
        probe.RedirectStandardError=probe.RedirectStandardInput=probe.RedirectStandardOutput=true;
        using var server=System.Diagnostics.Process.Start(probe)??throw new InvalidOperationException();
        var drain=Task.WhenAll(server.StandardOutput.BaseStream.CopyToAsync(Stream.Null,token),
            server.StandardError.BaseStream.CopyToAsync(Stream.Null,token));
        try
        {
            var roles=await CodexProcesses.DetailedSnapshot(token);
            Check(roles.Any(item=>item.Id==server.Id && item.Role==ProcessRole.AppServer),
                "A live app-server is distinguished from interactive CLI processes");
        }
        finally
        {
            server.StandardInput.Close();
            await Task.WhenAll(server.WaitForExitAsync(token),drain).WaitAsync(TimeSpan.FromSeconds(15),token);
        }
    }
    Check(set.Has("exec") && set.Has("resume id") && set.Has("fork id"),"Help verifies execution and both interactive session selectors");
    var cmdHelp=await Processes.Run(Processes.Codex(s,false,"exec","--help"),6,token);
    foreach(var flag in new[]{"--skip-git-repo-check","--json","--sandbox"})
        if(!CapabilityEngine.Flags(cmdHelp.Output).Contains(flag)) throw new InvalidDataException("Missing exec "+flag);
    var commandNames=CapabilityEngine.Commands(cmdHelp.Output);
    Check(commandNames.Contains("resume") && commandNames.Contains("fork"),"Help verifies both exec subcommands");
    if(Environment.GetEnvironmentVariable("COG_TEST_MXC")=="1" && set.Has("sandbox probe") &&
        Discovery.ParseVersion(install.Version)>=new Version(0,177,4))
    {
        var permission=s.Snapshot();
        permission.PowerShellPath=(await Discovery.PowerShell("",token)).First(x=>x.Eligible).Path;
        permission.UseMxcSandbox=true;
        var originalShell=permission.PowerShellPath;
        Check(await WorkspacePermissions.Inspect(permission,token)==WorkspacePermission.WorkspaceWrite,"Workspace-write context confirmed by official debug command");
        var outcome=await WorkspacePermissions.VerifyMxc(permission,token);
        Check(outcome==WorkspaceProbeOutcome.Verified && originalShell==permission.PowerShellPath &&
            !Directory.EnumerateFileSystemEntries(project,".cog-permission-*").Any(),"MXC exact write in disposable folder preserves the terminal selection");
    }
    await using var fixture=new Fixture();
    var model=set.Models.First(m=>m.Efforts.Length>0);
    File.WriteAllText(Path.Combine(s.CodexHome,"config.toml"),$$"""
        model_provider = "fixture"
        model = "{{model.Name}}"
        sandbox_mode = "read-only"
        [model_providers.fixture]
        name = "COG loopback fixture"
        base_url = "{{fixture.BaseUrl}}"
        wire_api = "responses"
        requires_openai_auth = false
        """,new UTF8Encoding(false));
    async Task<string> Turn(string action="",string id="")
    {
        var before=fixture.Turns;
        var arguments=new List<string>{"exec","--sandbox","read-only"};
        if(action!="") arguments.Add(action);
        arguments.AddRange(["--skip-git-repo-check","--json"]);
        if(id!="")arguments.Add(id);
        arguments.Add("Return the fixture marker.");
        var info=Processes.Codex(s,false,[..arguments]);
        info.StandardOutputEncoding=Encoding.UTF8;
        var result=await Processes.Run(info,35,token);
        if(result.ExitCode!=0)
        {
            Console.Error.WriteLine($"Test turn failed ({result.ExitCode}), loopback turns {fixture.Turns}.");
            if(Environment.GetEnvironmentVariable("COG_FIXTURE_DEBUG")=="1")
                Console.Error.WriteLine(string.Join("\n",result.Output.Split('\n').Where(x=>x.StartsWith("error:",StringComparison.OrdinalIgnoreCase) || x.StartsWith("Error: ")).Take(3)));
            throw new InvalidOperationException("Isolated exec failed.");
        }
        Check(fixture.Turns==before+1 && result.Output.Contains("COG_FIXTURE_OK"),"Loopback turn completed via exec "+(action==""?"new":action));
        foreach(string row in result.Output.Split('\n').Where(r=>r.StartsWith('{')))
        {
            using var e=JsonDocument.Parse(row);
            if(e.RootElement.GetProperty("type").GetString()=="thread.started")
                return Guid.Parse(e.RootElement.GetProperty("thread_id").GetString()!).ToString();
        }
        throw new InvalidDataException("No thread was returned");
    }
    string original=await Turn();
    string resumed=await Turn("resume",original);
    string forked=await Turn("fork",original);
    Check(original==resumed && forked!=original,"Resume keeps the original ID and fork creates a separate ID");
    var page=await SessionInventory.List(s,set,null,token);
    Check(page.Sessions.Any(i=>i.Id==original) && page.Sessions.Any(i=>i.Id==forked),"Official inventory preserves the original and the fork");
    Check(page.Sessions.All(i=>i.Directory==project && i.Created!=null && i.Updated!=null),"Session metadata preserves Unicode working roots and times");
    foreach(var action in new[]{SessionAction.Resume,SessionAction.Fork})
    {
        var selected=LaunchPlan.Create(s,set,new(action,original));
        var parsed=await Processes.Run(Processes.Codex(s,false,[..selected.Arguments,"--help"]),6,token);
        Check(parsed.ExitCode==0 && parsed.Output.Contains("Usage: codex "+action.ToString().ToLowerInvariant()),"Interactive "+action+" command with fixture ID accepted");
    }
    reports.Add(new {install.Version,channel=install.Channel.ToString(),set.Commands,set.Options,set.Approvals,set.Sandboxes,set.Interfaces,
        modelCount=set.Models.Length,checks});
}
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
File.WriteAllText(output,JsonSerializer.Serialize(new{dateUtc=DateTime.UtcNow,reports},new JsonSerializerOptions{WriteIndented=true}));
return 0;
