using Cog;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

internal static class AdaptiveTests
{
    static CapabilitySet Fixture(string path)=>new(path,"0.169.0","fixture",DateTimeOffset.UtcNow,
        ["--cd","--model","--profile","--config","--sandbox","--ask-for-approval","--no-alt-screen"],[],
        ["workspace-write","read-only","danger-full-access"],["on-request","never"],["sandbox probe"],[]);
    internal static ProcessStartInfo Terminal(Settings settings,bool full)
        =>LaunchPlan.Create(settings,Fixture(settings.CodexPath),new(Sandbox:full?"danger-full-access":"workspace-write",Approval:"on-request")).Start;
    static bool Rejected(Action action)
    {
        try{action();return false;}catch(Exception e) when (e is InvalidOperationException or InvalidDataException or ArgumentException or NotSupportedException) { return true; }
    }
    private sealed class OfflineHandler: HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel)=>throw new HttpRequestException("Offline");
    }
    public static async Task Run(string root,Settings s,Installation cli,Installation shell,List<Installation> candidates,Action<string,bool> check)
    {
        var token=CancellationToken.None;
        check("PowerShell alias resolves to a verified executable",shell.Eligible && !Discovery.IsAlias(shell.Path) && Discovery.ParseVersion(shell.Version).Major>=7);
        check("Npm metadata and launcher discovered",cli.Channel==Distribution.Npm && Discovery.Package(cli.Package)?.Version==cli.Version);
        foreach(var ext in new[]{".cmd",".ps1",".js"})
            check("Verified public Codex entry "+ext,candidates.Any(i=>i.Eligible && i.Path.EndsWith(ext) && i.Version==cli.Version));
        check("Multiple public entry points share one package",candidates.Count(i=>i.Package==cli.Package && i.Eligible)>=2);
        foreach(string ext in new[]{".cmd",".ps1"})
        {
            string path=candidates.First(i=>i.Eligible && i.Package==cli.Package && i.Path.EndsWith(ext)).Path;
            string body=File.ReadAllText(path);
            string entry=Path.GetRelativePath(Path.GetDirectoryName(path)!,Discovery.Package(cli.Package)!.Value.Bin);
            check(ext+" full npm template matches the declared entry",LauncherIdentity.IsGeneratedShim(body,entry,ext));
            check(ext+" modified shim is not silently trusted",!LauncherIdentity.IsGeneratedShim(body+"\r\necho additional step",entry,ext)
                && !LauncherIdentity.IsGeneratedShim(body,@"node_modules\@openai\codex\other.js",ext));
        }
        check("No private vendor outvotes public entry", !cli.Path.Contains(@"\vendor\"));
        var tools=Discovery.SystemTools(await Discovery.Packages(token),Discovery.TerminalPath());
        check("Terminal alias separated from underlying Windows package",tools.Any(t=>t.Name=="Windows Terminal" && t.Path.EndsWith("WindowsTerminal.exe") && t.Activation.Contains("alias")));
        check("Command Prompt distinguished from PowerShell",tools.Any(t=>t.Name=="Command Prompt" && t.Path==Processes.CommandPrompt));
        check("Desktop package distinct from the npm CLI",tools.Any(t=>t.Name=="Codex Desktop" && t.Version!=cli.Version));
        check("Default home handles empty environment",CodexDirectory.Resolve("")==CodexDirectory.Default && CodexDirectory.Resolve(null)==CodexDirectory.Default);
        check("Explicit home takes priority",CodexDirectory.Resolve(s.CodexHome)==s.CodexHome);
        var homeFiles=CodexDirectory.Inspect(s.CodexHome);
        check("Codex home inspects metadata only",homeFiles.Length>=11 && !homeFiles.Any(f=>f.Name.Contains("auth") || f.Name.Contains("sqlite")));
        check("Google Chrome cannot be reclassified even by old checkbox", Browser.Classify("chrome.exe","Google Chrome",true)==BrowserKind.Chrome);
        check("Chromium distribution requires affirmative evidence", Browser.Classify("chrome.exe","Chromium")==BrowserKind.Chromium &&
            Browser.Classify("chrome.exe","Chromium",true)==BrowserKind.UngoogledChromium);
        var browsers=Discovery.Browsers();
        check("Edge preferred, Chrome and Chromium distinct",Browser.Identify(browsers[0])==BrowserKind.Edge &&
            browsers.Any(b=>Browser.Identify(b)==BrowserKind.Chrome) && browsers.Any(b=>Browser.Identify(b)==BrowserKind.Chromium));
        var probe=await Discovery.Verify(Discovery.Classify(cli.Path,"fixture")!,s,token);
        var engine=new CapabilityEngine(root);
        var caps=await engine.Inspect(s,cli,probe.Help,true,token);
        check("CLI help enables installed features",new[]{"login status","device login","key via stdin","resume id","fork id","update","thread/list","review","exec","mcp list","plugin list"}.All(caps.Has));
        check("Individual options limited to declared values",caps.Approvals.SequenceEqual(["on-request","never"]) && caps.Sandboxes.Length==3 && !caps.Option("--full-auto"));
        check("Bundled model catalog and supported effort levels",caps.Models.Any(m=>m.Efforts.Length>0) && caps.Has("reasoning"));
        check("Cache hit tied to path, version, help and executable identity",engine.Cached(cli,caps.Identity)!=null &&
            engine.Cached(cli with {Version="99.42.1"},caps.Identity)==null && engine.Cached(cli,"changed")==null);
        var cache=Directory.EnumerateFiles(Path.Combine(root,"capabilities"),"*.dpapi").Single();
        File.WriteAllBytes(cache,Dpapi.Protect(JsonSerializer.SerializeToUtf8Bytes(caps with {VerifiedAt=DateTimeOffset.UtcNow.AddDays(-1)})));
        check("Expired capability records are ignored",engine.Cached(cli,caps.Identity)==null);
        File.WriteAllText(cache,"damaged");
        check("Unreadable capability cache does not block basic launch",engine.Cached(cli,caps.Identity)==null && LaunchPlan.CanLaunch(cli,s.WorkingDirectory));
        using var incomplete=JsonDocument.Parse("""{"oneOf":[{"properties":{"method":{"enum":["thread/list"]}}}],"properties":{"limit":{}}}""");
        check("Missing protocol safety filters disable session inventory",!SessionInventory.SupportsProtocol(incomplete.RootElement,incomplete.RootElement));
        check("Credential strings cannot leak through formatting",!new Credential(Guid.NewGuid(),"label","user",CredentialKind.ServicePassword,"fixture-private").ToString().Contains("fixture-private"));
        const string metadata="""[{"name":"local-tools","enabled":true,"env":{"TOKEN":"private-field"},"url":"https://example.invalid/?password=private-field"},{"name":"sk-fixture","enabled":true}]""";
        foreach(var type in new[]{"mcp","plugin"})
            check(type+" list emits only display names and status",Extensions.Parse(type,metadata).SequenceEqual(["local-tools   •   enabled"]));
        check("Feature output rejects unrelated lines",Extensions.Parse("features","feature_one stable true\nprivate-field").Length==1);
        var unknown=CapabilityEngine.Parse(cli.Path,"47.0.0","future","Usage: codex [OPTIONS]\nOptions:\n  --future\n    This is not a --model option.\n");
        var basic=s.Snapshot(); basic.PowerShellPath=basic.BrowserPath="";
        check("Future CLI still starts with working directory and no obsolete flags",LaunchPlan.Create(basic,unknown,LaunchPlan.Defaults(unknown)).Arguments.Length==0);
        check("Missing browser and shell cannot block local launch",LaunchPlan.CanLaunch(cli,s.WorkingDirectory) && !LaunchPlan.Create(basic,caps,LaunchPlan.Defaults(caps)).Start.CreateNoWindow);
        basic.Model="missing";
        check("Unsupported flags refused individually",Rejected(()=>LaunchPlan.Create(basic,unknown,new())) && !unknown.Option("--model"));
        check("Unknown CLI rejected if version identity absent",CapabilityEngine.VersionOf(new(0,"not-codex 1.0.0"))==null && CapabilityEngine.VersionOf(new(0,"codex-cli 72.1.0-alpha.1"))=="72.1.0-alpha.1");
        foreach(var action in new[]{SessionAction.Resume,SessionAction.Fork})
        {
            string id=Guid.NewGuid().ToString();
            var plan=LaunchPlan.Create(s,caps,new(action,id));
            check(action+" by ID keeps saved permissions and workspace",plan.Arguments.SequenceEqual([action.ToString().ToLowerInvariant(),id]));
            check(action+" official picker and last",LaunchPlan.Create(s,caps,new(action)).Arguments.Length==1 && LaunchPlan.Create(s,caps,new(action,Last:true)).Arguments.Last()=="--last");
            check(action+" rejects arbitrary session arguments",Rejected(()=>LaunchPlan.Create(s,caps,new(action,"--dangerous"))));
        }
        check("No unconfirmed automatic approval or bypass",!LaunchPlan.Create(s,caps,LaunchPlan.Defaults(caps)).Sensitive &&
            LaunchPlan.Create(s,caps,new(Bypass:true)).Sensitive && Rejected(()=>LaunchPlan.Create(s,caps,new(Bypass:true,Approval:"never"))));
        var model=caps.Models.First(m=>m.Efforts.Length>0);
        var withModel=s.Snapshot();withModel.Model=model.Name;withModel.Reasoning=model.Efforts[0];
        check("Effort must match bundled model",LaunchPlan.Create(withModel,caps,new()).Arguments.Contains("model_reasoning_effort="+model.Efforts[0]));
        withModel.Reasoning="unknown";
        check("Guessed effort refused",Rejected(()=>LaunchPlan.Create(withModel,caps,new())));
        check("Reject apparent credentials in identifier fields",!LaunchPlan.Identifier("sk-fake-key",true) && !LaunchPlan.Identifier("ghp_fixture",true));
        var page=await SessionInventory.List(s,caps,null,token);
        check("Official stdio handshake and thread/list in empty home",page.Sessions.Length==0);
        var fakeId=Guid.NewGuid().ToString();
        using var sample=JsonDocument.Parse(JsonSerializer.Serialize(new{data=new[]{new{id=fakeId,cwd=root,preview="PRIVATE-PROMPT",createdAt=1700000000,updatedAt=1700000001,cliVersion=cli.Version,status=new{type="idle"}}}}));
        var parsed=SessionInventory.Parse(sample.RootElement);
        check("Session metadata omits text and keys",parsed.Sessions.Single().Id==fakeId && parsed.Sessions.Single().State=="Idle"&&!JsonSerializer.Serialize(parsed).Contains("PRIVATE-PROMPT"));
        var active=CodexProcesses.Snapshot();
        check("Multiple live CLI instances distinguished from support processes",active.Count(p=>p.Role==ProcessRole.Cli)>=2 && active.Any(p=>p.Role==ProcessRole.CodeHost) && active.Any(p=>p.Role==ProcessRole.SandboxService));
        var original=active.Where(p=>p.Role==ProcessRole.Cli).ToArray();
        check("Refuse to replace a busy CLI",Updates.Busy(active,cli) && !Updates.Busy([],cli) && Updates.Busy([new(1,ProcessRole.Unclassified,null,null)],cli));
        check("An App Server or ACP adapter is separate from terminal sessions and blocks in-place CLI updates",
            CodexProcesses.Classify("codex-acp","fixture")==ProcessRole.AcpAdapter &&
            CodexProcesses.Classify("codex-exec-server","fixture")==ProcessRole.ExecServer &&
            new[]{ProcessRole.AppServer,ProcessRole.AcpAdapter,ProcessRole.ExecServer}.All(role=>
                Updates.Busy([new(1,role,null,"fixture")],cli) && !CodexProcesses.Label(role).Contains("CLI process")));
        var channel=await Updates.Channel(cli,caps,token);
        check("Update channel confirmed with npm prefix and root",channel.Supported && channel.Command.Contains("@openai/codex@latest"));
        check("No assumed npm updater for unknown channel",!(await Updates.Channel(cli with {Channel=Distribution.Native},caps,token)).Supported);
        bool failed=false;
        try{await Updates.Check(token,new HttpClient(new OfflineHandler()));}catch(HttpRequestException){failed=true;}
        check("Offline update failure preserves launch",failed && LaunchPlan.CanLaunch(cli,root));
        string json="""{"tag_name":"rust-v1.2.3","draft":false,"prerelease":false,"published_at":"2026-01-01T00:00:00Z","body":"sample"}""";
        var newer=Updates.Parse(json);
        check("Stable update metadata rejects draft and injected tags",newer.Version=="1.2.3" && Rejected(()=>Updates.Parse(json.Replace("1.2.3","1.2.3&extra"))) && Rejected(()=>Updates.Parse(json.Replace("false","true"))));
        failed=false;
        try {await Updates.Start(s,cli,caps,newer,channel,false,token);}catch(InvalidOperationException){failed=true;}
        check("No update without authorization",failed);
        var proposed=await Updates.Prepare(s,cli,caps,newer,channel,true,token);
        check("Authorized update plan revalidates the npm installer without executing it",proposed.Environment["COG_ARG_0"]==channel.Program &&
            proposed.Environment["COG_ARG_1"]=="install" && proposed.Environment["COG_ARG_2"]=="-g" &&
            proposed.Environment["COG_ARG_3"]=="@openai/codex@latest" && !proposed.CreateNoWindow);
        failed=false;
        try{await Updates.Prepare(s,cli,caps,newer,channel with {Program=cli.Path},true,token);}catch(InvalidOperationException){failed=true;}
        check("An updater path changed since confirmation cannot be used",failed);
        var resources=await ResourceMonitor.Sample(root,token);
        check("Guardian CPU, RAM, disk and GPU telemetry",resources.Cpu is >=0 and <=100 && resources.MemoryTotal>0 && resources.DiskTotal>0 && resources.Gpu!="Unknown" && resources.Vram!="Unknown");
        check("High CPU alone is not failure",(resources with {Cpu=100}).Summary==resources.Summary);
        await Checks(root,s,cli,check);
        var after=CodexProcesses.Snapshot();
        check("Existing CLI PIDs and start times preserved",original.All(p=>after.Any(q=>p.Id==q.Id&&p.Started==q.Started)));
    }

    static async Task Checks(string root,Settings settings,Installation cli,Action<string,bool> check)
    {
        using var machine=new Readiness();
        var blocked=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var running=machine.Run(Instrument.Browser,TimeSpan.FromMilliseconds(250),_=>blocked.Task,_=>(InstrumentState.AVAILABLE,"late"));
        check("Launch is independent during optional discovery",machine[Instrument.Browser].State==InstrumentState.DISCOVERING && LaunchPlan.CanLaunch(cli,root));
        await running;
        check("A hung provider is bounded even when ignoring cancellation",machine[Instrument.Browser].State==InstrumentState.DEGRADED);
        var pending=machine.Run(Instrument.GitHub,TimeSpan.FromMinutes(1),_=>blocked.Task,_=>(InstrumentState.AVAILABLE,"late"));
        machine.Cancel(Instrument.GitHub); await pending;
        check("Discovery cancellation is scoped",machine[Instrument.GitHub].State==InstrumentState.CANCELLED);
        var obsolete=machine.Run(Instrument.GitHub,TimeSpan.FromMinutes(1),_=>blocked.Task,_=>(InstrumentState.AVAILABLE,"obsolete"));
        await machine.Run(Instrument.GitHub,TimeSpan.FromSeconds(2),_=>Task.FromResult(true),_=>(InstrumentState.AVAILABLE,"fresh"));
        blocked.SetResult(true);await obsolete;
        check("Retry wins over a stale response",machine[Instrument.GitHub].Detail=="fresh");
        await machine.Run<bool>(Instrument.Authentication,TimeSpan.FromSeconds(2),_=>throw new IOException(),_=>(InstrumentState.AUTH_REQUIRED,"unexpected"));
        check("Authentication error cannot invalidate launch",machine[Instrument.Authentication].State==InstrumentState.FAILED && LaunchPlan.CanLaunch(cli,root));
        var project=Directory.CreateDirectory(Path.Combine(root,"München 東京 & O'Brien (100%) ! ^")).FullName;
        var marker=Path.Combine(root,"unexpected");
        foreach(var ext in new[]{".cmd",".ps1"})
        {
            string path=Path.Combine(project,"codex"+ext);
            File.WriteAllText(path,ext==".cmd"
                ?"@echo off\r\nif \"%~1\"==\"--version\" (echo codex-cli 72.1.0& exit /b 0)\r\nif \"%~1\"==\"--help\" (echo Usage: codex [OPTIONS]& exit /b 0)\r\nif \"%~1\"==\"%CD%\" exit /b 37\r\nexit /b 2"
                :"if($args[0] -eq '--version'){'codex-cli 72.1.0';exit 0};if($args[0] -eq '--help'){'Usage: codex [OPTIONS]';exit 0};if($args[0] -eq $PWD.Path){exit 37};exit 2");
            var s=settings.Snapshot();s.WorkingDirectory=project;s.CodexPath=path;
            var verify=await Discovery.Verify(Discovery.Classify(path,"configured")!,s,default);
            check(ext+" launcher with Unicode and shell metacharacters",verify.Install.Eligible);
            var info=Processes.Codex(s,false,project);
            check(ext+" preserves argument boundaries, cwd and exit code",(await Processes.Run(info,8)).ExitCode==37);
            check(ext+" path preview uses PowerShell literals",Processes.Preview(info).Contains("O''Brien") && !File.Exists(marker));
            string identity=CapabilityEngine.Identity(verify.Install,verify.Help);
            new InstallStore().Change(index=>LauncherIdentity.ReviewFile(index,ToolId.Codex,path,LauncherIdentity.Digest(path),false));
            var plan=LaunchPlan.Create(s,Fixture(path),new());
            plan.RecheckPrograms();
            var changedShell=s.Snapshot();changedShell.PowerShellPath=path;
            check(ext+" an untrusted shell is excluded from subsequent checks",LauncherIdentity.CheckedSelection(changedShell).PowerShellPath=="" && s.PowerShellPath!="");
            File.AppendAllText(path,"\n");
            check(ext+" changed launcher invalidates cache",identity!=CapabilityEngine.Identity(verify.Install,verify.Help));
            check(ext+" replacement after approval blocks launch and sign-in checks",
                Rejected(plan.RecheckPrograms) && Rejected(()=>LauncherIdentity.CheckedSelection(s)));
            bool read=false,refused=false;
            using var login=new LoginCoordinator();
            try{await login.UseApiKey(s,()=>{read=true;return "synthetic";});}
            catch(InvalidOperationException){refused=true;}
            check(ext+" replacement blocked before reading the vault",refused && !read);
        }
        check("Unsafe batch arguments rejected",Rejected(()=>Processes.Tool(Path.Combine(project,"codex.cmd"),["x\" & echo bad"])));
        var future=settings.Snapshot();
        string cold=Path.Combine(root,"cold.cmd");
        File.WriteAllText(cold,"""
            @echo off
            if "%~1"=="--help" (echo Usage: codex [OPTIONS]& exit /b 0)
            if exist "%~dp0warmed" (echo codex-cli 72.1.0& exit /b 0)
            type nul > "%~dp0warmed"
            "%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command "Start-Sleep -Seconds 45"
            exit /b 8
            """);
        var retries=new List<string>();
        var warmed=await Discovery.Verify(Discovery.Classify(cold,"test publisher")!,future,default,firstRun:true,retrying:retries.Add);
        check("A slow private first launch retries only the timed-out version probe",warmed.Install.Eligible && retries.SequenceEqual(["--version"]));
        File.WriteAllText(cold,"@echo off\r\nexit /b 2\r\n");
        retries.Clear();
        var bad=await Discovery.Verify(Discovery.Classify(cold,"test publisher")!,future,default,firstRun:true,retrying:retries.Add);
        check("A rejected private tool is never retried as a cold start",!bad.Install.Eligible && retries.Count==0);
        string probe=Path.Combine(root,"recheck.cmd");
        File.WriteAllText(probe,"""
            @echo off
            if "%~1"=="--version" (echo codex-cli 72.1.0& exit /b 0)
            if exist "%~dp0answered" (echo Usage: codex [OPTIONS]& exit /b 0)
            type nul > "%~dp0answered"
            "%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command "Start-Sleep -Seconds 20"
            exit /b 8
            """);
        retries.Clear();
        var known=Discovery.Classify(probe,"test selection")!;
        var slowHelp=await Discovery.Verify(known,future,default,retrying:retries.Add,recheck:true);
        check("Rechecking a previously working CLI retries just the timed-out help command",
            slowHelp.Install.Eligible && retries.SequenceEqual(["--help"]));
        File.WriteAllText(probe,"@echo off\r\nexit /b 5\r\n");
        retries.Clear();
        var rejected=await Discovery.Verify(known,future,default,retrying:retries.Add,recheck:true);
        check("A failed command does not get a recheck retry",!rejected.Install.Eligible && retries.Count==0);
        using(var cancel=new CancellationTokenSource())
        {
            cancel.Cancel();
            try{await Discovery.Verify(known,future,cancel.Token,retrying:retries.Add,recheck:true);check("Recheck cancellation",false);}
            catch(OperationCanceledException){check("Recheck respects caller cancellation",retries.Count==0);}
        }
        future.CodexPath=Path.Combine(root,"future.cmd");
        async Task<CapabilitySet> Observe(string version,string flags)
        {
            File.WriteAllText(future.CodexPath,"@echo off\r\nif \"%~1\"==\"--version\" (echo codex-cli "+version+"& exit /b 0)\r\necho Usage: codex [OPTIONS]\r\necho Options:\r\necho   "+flags+"\r\nexit /b 0\r\n");
            var pair=await Discovery.Verify(Discovery.Classify(future.CodexPath,"future")!,future,default);
            return await new CapabilityEngine(root).Inspect(future,pair.Install,pair.Help,false,default);
        }
        var v1=await Observe("98.0.0","--model");
        var v2=await Observe("99.0.0","--profile");
        var v3=await Observe("99.0.0","--future-option");
        check("Future upgrade invalidates the old interface at the same path",v1.Option("--model") && !v2.Option("--model") && v2.Option("--profile"));
        check("Same-version launcher replacement triggers new probes",!v3.Option("--profile") && v3.Option("--future-option") && v2.Identity!=v3.Identity);
        check("Future binary has a basic launch without unverified controls",LaunchPlan.Create(future,v3,new()).Arguments.Length==0 && !v3.Has("sandbox probe") && !v3.Has("thread/list"));
        string standalone=Path.Combine(root,"standalone fixture");
        string releases=Path.Combine(standalone,"packages","standalone","releases");
        var versionFolder=Directory.CreateDirectory(Path.Combine(releases,"70.1.0-x86_64-pc-windows-msvc"));
        var exe=Path.Combine(versionFolder.CreateSubdirectory("bin").FullName,"codex.exe");
        File.Copy(Environment.ProcessPath!,exe);
        string manifest=Path.Combine(versionFolder.FullName,"codex-package.json");
        File.WriteAllText(manifest,"""{"version":"70.1.0","variant":"codex","entrypoint":"bin/codex.exe"}""");
        string current=Path.Combine(Directory.GetParent(releases)!.FullName,"current");
        var junction=Processes.StartInfo(settings.PowerShellPath,"-NoProfile","-Command",
            "$ErrorActionPreference='Stop'; $null=New-Item -ItemType Junction -Path $env:COG_LINK -Target $env:COG_RELEASE");
        junction.Environment["COG_LINK"]=current;
        junction.Environment["COG_RELEASE"]=versionFolder.FullName;
        check("Isolated standalone junction fixture",(await Processes.Run(junction,8)).ExitCode==0);
        string publicExe=StandalonePackage.Launchers(standalone).First();
        check("Windows standalone current package validated by junction, path, version and manifest",
            StandalonePackage.VerifiedRoot(standalone,publicExe,"70.1.0")==versionFolder.FullName &&
            Discovery.QuickCandidates("",standalone).Any(c=>c.Path==publicExe));
        check("A copied executable cannot claim standalone update ownership",
            StandalonePackage.VerifiedRoot(standalone,Environment.ProcessPath!,"70.1.0")==null &&
            StandalonePackage.VerifiedRoot(standalone,publicExe,"70.1.1")==null);
        File.WriteAllText(manifest,"{}");
        check("Incomplete standalone metadata disables its update channel",StandalonePackage.VerifiedRoot(standalone,publicExe,"70.1.0")==null);
        string profile=Directory.CreateDirectory(Path.Combine(root,"migrate")).FullName;
        var store=new SettingsStore(profile);
        string previous=JsonSerializer.Serialize(new{WorkingDirectory=project,CodexHome=settings.CodexHome,DarkTheme=false,ExpertMode=true,PollSeconds=90,FutureField="unrelated"});
        File.WriteAllText(store.FilePath,previous);
        var old=store.Load();
        check("V2 settings migrate in memory without rewriting files",old.SchemaVersion==3 && !old.DarkTheme && old.ExpertMode && old.CodexHome==settings.CodexHome && File.ReadAllText(store.FilePath)==previous);
        string missing=Path.Combine(project,"moved");
        File.WriteAllText(store.FilePath,JsonSerializer.Serialize(new{WorkingDirectory=missing,CodexHome=settings.CodexHome,ExpertMode=true}));
        check("Moved project does not discard other preferences",store.Load().ExpertMode && Rejected(()=>store.Load().Validate()));
        File.WriteAllText(store.FilePath,previous);
        old.DarkTheme=true; old.PollSeconds=240;
        var backup=store.Save(old)!;var preview=store.Preview(backup);
        check("Encrypted backup, SHA-256 and selective preview",store.Verify(backup) && File.Exists(backup+".sha256") && preview.Changes.Length==2);
        check("Restore needs human authorization",Rejected(()=>store.RestoreSelected(preview,["DarkTheme"],false)));
        store.RestoreSelected(preview,["DarkTheme"],true);
        check("Selective restore retains newer and unknown preferences",!store.Load().DarkTheme && store.Load().PollSeconds==240 && File.ReadAllText(store.FilePath).Contains("unrelated"));
        check("Stale restore rejected",Rejected(()=>store.RestoreSelected(preview,["PollSeconds"],true)));
        File.AppendAllText(backup,"x");
        check("Tampered encrypted backups rejected",!store.Verify(backup) && Rejected(()=>store.Preview(backup)));
        var exported=SettingsStore.Export(old);
        check("Portable preference export excludes paths and unrecognized fields",!exported.Contains("WorkingDirectory") && !exported.Contains("FutureField") && !exported.Contains("CodexHome"));
        var projects=new ProjectHistory(profile);
        projects.Update(project,true);projects.Update(project);
        check("Favorite and recent projects use encrypted history",projects.Read().Single() is {Favorite:true,Opened:not null} && !Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(profile,"projects.dpapi"))).Contains("München"));
        const string name="universal-development-infrastructure.json";
        check("Unavailable registry independent",InstrumentRegistry.Read(profile,name).State==InstrumentState.UNAVAILABLE);
        string registry=Path.Combine(Directory.CreateDirectory(Path.Combine(profile,"instruments")).FullName,name);
        File.WriteAllText(registry,"{");
        check("Corrupt registry preserved",InstrumentRegistry.Read(profile,name).State==InstrumentState.DEGRADED && File.ReadAllText(registry)=="{");
        File.WriteAllText(registry,JsonSerializer.Serialize(new{instruments=new[]{new{name="Rust",version="1.2.3",path=cli.Path,secret="fixture"}}}));
        var reg=InstrumentRegistry.Read(profile,name);
        check("Universal registry reads only named metadata",reg.State==InstrumentState.AVAILABLE && reg.Entries["rust"].Version=="1.2.3" && !JsonSerializer.Serialize(reg).Contains("fixture"));
        var report=await Infrastructure.Inspect(CodexDirectory.Effective,default);
        string[] required=["Python","Anaconda","Flutter","Dart","Android SDK","Android CLI","ADB","Android Emulator","Android NDK","Java","Gradle","Rust","Cargo","Rustup","CMake","Ninja","Visual Studio","MSVC","MSBuild","CUDA","NVIDIA GPU"];
        check("Shared Android registry and tool metadata",report.Android.State==InstrumentState.AVAILABLE && report.Rows.Any(r=>r.Name=="Android SDK"&&r.State==InstrumentState.AVAILABLE) && required.All(n=>report.Rows.Any(row=>row.Name==n)));
        check("Shared universal registry and verified artifacts",report.Universal.State==InstrumentState.AVAILABLE && report.Universal.Entries.Count>10 && report.Rows.Any(r=>r.Limitation.Contains("SHA-256 matches")));
    }
}
