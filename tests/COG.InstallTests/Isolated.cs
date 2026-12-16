using Cog;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

internal static partial class Program
{
    static async Task MustFail<T>(Func<Task> action,string message,string? expected=null) where T:Exception
    {
        try{await action();}
        catch(T error) when(expected==null || error.Message.Contains(expected,StringComparison.Ordinal)){Check(true,message);return;}
        throw new InvalidOperationException(message+" should fail");
    }
    sealed class ScriptedHandler(Func<HttpRequestMessage,HttpResponseMessage> handler):HttpMessageHandler
    {
        public int Count{get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken cancel)
        {Count++;return Task.FromResult(handler(message));}
    }
    sealed class FakeCatalog:IReleaseSource
    {
        public List<ToolId> Requests=[];
        public string Constraint=">=20";
        public Task<PackageRelease> Resolve(ToolId id,string version,SourceKind source,bool preview,CancellationToken token)
        {
            Requests.Add(id);
            if(id==ToolId.Java && version is "17" or "21" or "25")version+=".0.1+3";
            if(version=="")version=id switch {ToolId.Acp=>"2.16.0",ToolId.Codex=>"0.178.0",ToolId.Node=>"26.15.0",_=>"1.1.1"};
            return Task.FromResult(new PackageRelease(id,version,"fixture","fixture",id==ToolId.Cog?PackageFormat.Setup:PackageFormat.Zip,
                [Sample], "https://github.com/",NodeRanges:id==ToolId.Acp?[Constraint]:null,CodexRange:id==ToolId.Acp?"^0.177.4":null,
                SuppliedCodex:id==ToolId.Acp?"0.177.4":null,BundledNpm:id==ToolId.Node?"11.21.3":null));
        }
    }
    static readonly byte[] Bytes=Encoding.UTF8.GetBytes("publisher verified bytes");
    static readonly Payload Sample=new("fixture",new Uri("https://registry.npmjs.org/cog-test-fixture"),
        "sha256:"+Convert.ToHexStringLower(SHA256.HashData(Bytes)),Bytes.Length,"Test digest");
    static HttpResponseMessage Reply(byte[] data)=>new(HttpStatusCode.OK){Content=new ByteArrayContent(data)};
    static async Task Isolated(string profile,CancellationToken cancel)
    {
        var store=new InstallStore(profile);
        var index=store.Load();
        var catalog=new FakeCatalog();
        var planner=new InstallPlanner(catalog);
        var request=new InstallRequest(Tools.Essentials);
        var inventory=new Dictionary<ToolId,ToolStatus>();
        Task<InstallPlan> Plan()=>planner.Plan(request,index,inventory,cancel);
        var fresh=await Plan();
        Check(fresh.Allowed && fresh.Changes.Select(e=>e.Id).SequenceEqual([ToolId.Codex,ToolId.Node,ToolId.Acp]),"Empty inventory and no managers resolve all standard prerequisites");
        Check(!fresh.Entries.Any(e=>e.Id is ToolId.PowerShell or ToolId.Git or ToolId.GitHub),"No optional shell or Git requirement");
        Check(fresh.Entries.Single(e=>e.Id==ToolId.Npm).Current.Status==Health.Missing,"Included dependencies are not described as verified before setup");
        var cliOnly=await planner.Plan(new([ToolId.Codex]),index,inventory,cancel);
        var installed=new Dictionary<ToolId,ToolStatus>{{ToolId.Cog,new(ToolId.Cog,Health.Verified,"3.0.0")}};
        var combined=await planner.Plan(new([ToolId.Cog,ToolId.Go,ToolId.DotNet],Versions:new Dictionary<ToolId,string>
            {{ToolId.Cog,"3.1.0"}}),index,installed,cancel);
        Check(combined.Changes.Select(e=>e.Id).SequenceEqual([ToolId.DotNet,ToolId.Go,ToolId.Cog]),
            "Mixed plans finish all tools before handing off to COG setup");
        var older=await planner.Plan(new([ToolId.Cog],Versions:new Dictionary<ToolId,string>{{ToolId.Cog,"2.0.0"}}),index,installed,cancel);
        Check(!older.Allowed && older.Changes.Length==0,"Self-update cannot silently downgrade the current application");
        Check(WindowsPackages.MatchesRuntime(ToolId.Java,"21.0.13.102","21.0.13.1") &&
            !WindowsPackages.MatchesRuntime(ToolId.Java,"21.0.13.102","17.0.13.1") &&
            !WindowsPackages.MatchesRuntime(ToolId.Codex,"0.178.0","0.177.4"),
            "WinGet verification rejects a working but shadowing runtime from another version");
        Check(ToolId.Rust.PackageId()==null && ToolId.Cargo.PackageId()==null,"Rustup versions never satisfy a compiler version requirement");
        CodexProcess[] activeAdapter=[new(7,ProcessRole.AcpAdapter,null,null)];
        Check(WindowsPackages.BlocksUpdate(ToolId.Codex,activeAdapter) && WindowsPackages.BlocksUpdate(ToolId.Node,activeAdapter) &&
            !WindowsPackages.BlocksUpdate(ToolId.Ninja,activeAdapter),"An active adapter blocks changes to shared runtimes only");
        Check(cliOnly.Entries.Length==1 && cliOnly.Changes[0].Dependencies.Length==0,"Native CLI has no Node, ACP, npm or WinGet requirement");
        var useNpm=await planner.Plan(new([ToolId.Codex],Source:SourceKind.Npm),index,inventory,cancel);
        Check(useNpm.Entries.Select(e=>e.Id).SequenceEqual([ToolId.Node,ToolId.Npm,ToolId.Codex]),"Optional npm distribution has the proper dependency order");
        inventory[ToolId.Codex]=new(ToolId.Codex,Health.Verified,"0.177.4",Path.Combine(profile,"codex.cmd"),Ownership.PackageManager);
        inventory[ToolId.Node]=new(ToolId.Node,Health.Verified,"24.15.0","",Ownership.SystemManaged);
        inventory[ToolId.Npm]=new(ToolId.Npm,Health.Verified,"11.0.0");
        var reuse=await Plan();
        Check(reuse.Changes is [{Id:ToolId.Acp,ExternalCodex:not null}],"Existing compatible installation reused");
        inventory[ToolId.Node]=new(ToolId.Node,Health.Verified,"14.19.0");
        Check((await Plan()).Changes[0].Id==ToolId.Node,"Incompatible Node version adds a private runtime");
        catalog.Constraint=">=99";
        Check(!(await Plan()).Allowed,"Unsupported adapter dependency blocks only that plan");
        catalog.Constraint=">=20";
        inventory[ToolId.Node]=new(ToolId.Node,Health.Verified,"26.14.0");
        inventory[ToolId.Npm]=new(ToolId.Npm,Health.Damaged);
        Check((await Plan()).Changes[0].Id==ToolId.Npm,"Broken npm wrapper triggers a scoped repair");
        inventory[ToolId.Acp]=new(ToolId.Acp,Health.Verified,"2.16.0");
        catalog.Requests.Clear();
        Check((await Plan()).Changes.Length==0 && catalog.Requests.Count==0,"Fully installed graph is idempotent and works offline");
        var saved=new InstallIndex{Location=index.Location};
        saved.Activate(new InstallReceipt(Guid.NewGuid(),ToolId.Acp,"2.16.0",profile,"adapter.js","fixture",ReleaseCatalog.Adapter,
            "fixture","","",DateTimeOffset.UtcNow,"x64",[ToolId.Node,ToolId.Npm],[]){NodeRanges=[">=20"]});
        var broken=new Dictionary<ToolId,ToolStatus>
        {
            [ToolId.Acp]=new(ToolId.Acp,Health.Incompatible,"2.16.0",Owner:Ownership.CogManaged){MissingRuntime=ToolId.Node},
            [ToolId.Node]=new(ToolId.Node,Health.Verified,"18.20.0")
        };
        var restoreNode=new InstallRequest([ToolId.Acp],PlanAction.Repair);
        var runtimePlan=await planner.Plan(restoreNode,saved,broken,cancel);
        Check(runtimePlan.Allowed && runtimePlan.Changes is [{Id:ToolId.Node}] && catalog.Requests.SequenceEqual([ToolId.Node]),
            "Unchanged ACP needs just a compatible runtime, without reinstalling ACP or npm");
        saved.Pins[ToolId.Node]="18.20.0";
        Check(!(await planner.Plan(restoreNode,saved,broken,cancel)).Allowed,"An incompatible Node pin blocks only the affected repair");
        string overrideFile=Path.Combine(profile,"unreviewed","codex.cmd");
        Directory.CreateDirectory(Path.GetDirectoryName(overrideFile)!);
        File.WriteAllText(overrideFile,"@exit /b 1");
        var priorDigest=LauncherIdentity.Digest(overrideFile);
        var unreviewed=new AcpEndpoint(Path.Combine(profile,"missing-adapter.js"),null,overrideFile);
        await MustFail<InvalidOperationException>(()=>AcpProtocol.Test(unreviewed,cancel,index:saved),"An unknown ACP override needs review","Review the selected Codex program");
        File.WriteAllText(overrideFile,"@exit /b 2");
        await MustFail<InvalidOperationException>(()=>AcpProtocol.Test(unreviewed,cancel,index:saved,approvedCliDigest:priorDigest),
            "An edited ACP override cannot use approval for its old bytes","selected Codex program changed");
        var update=new InstallRequest([ToolId.Codex],PlanAction.Update);
        Check((await planner.Plan(update,index,inventory,cancel)).Changes is [{Release.Version:"0.178.0"}],"Older CLI receives an explicit update plan");
        index.Ignored[ToolId.Codex]="0.178.0";
        Check((await planner.Plan(update,index,inventory,cancel)).Changes.Length==0,"Ignored update version is respected");
        index.Pins[ToolId.Codex]="0.177.4";
        Check((await planner.Plan(update,index,inventory,cancel)).Changes.Length==0,"Version pin is retained");
        await MustFail<InvalidOperationException>(()=>Task.FromResult(InstallPlanner.Order([ToolId.Codex],
            id=>id==ToolId.Codex?[ToolId.Acp]:[ToolId.Codex])),"Dependency cycle detected");
        Check(Tools.Satisfies("0.177.5","^0.177.4") && !Tools.Satisfies("0.178.0","^0.177.4") &&
            Tools.Satisfies("26.15.0","^22.22.2 || ^24.15.0 || >=26.0.0"),"Production npm version constraints");
        await MustFail<InvalidDataException>(()=>Task.FromResult(Tools.Version("0.999.0-beta.1")),"Preview version cannot be selected silently");
        var jvm=new Dictionary<ToolId,ToolStatus>{{ToolId.Java,new(ToolId.Java,Health.Verified,"17.0.0")}};
        var jupdate=await planner.Plan(new([ToolId.Java],PlanAction.Update),index,jvm,cancel);
        Check(jupdate.Changes.Single().Release!.Version=="17.0.1+3","Java updates stay on the selected LTS line");
        var j21=await planner.Plan(new([ToolId.Java],Constraints:new Dictionary<ToolId,string>{{ToolId.Java,"21"}}),index,jvm,cancel);
        Check(j21.Changes.Single().Release!.Version=="21.0.1+3","Separate Java line follows project requirements");
        Check(InstallPlanner.JavaSupported("9.1.0","25.0.1") && !InstallPlanner.JavaSupported("9.0.0","25.0.1") &&
            !InstallPlanner.JavaSupported("9.9.4","11.0.5") && InstallPlanner.JavaSupported("9.9.4","17.0.2"),
            "Gradle 9 running-JVM compatibility");
        var guarded=await planner.Plan(new([ToolId.Kotlin]),new InstallIndex {Location=Path.Combine(profile,"A & B")},jvm,cancel);
        Check(!guarded.Allowed && guarded.Entries.Last().Decision.Contains("Manage installation locations"),
            "Unsafe publisher batch folder blocked before download with recovery guidance");
        var preserved=Path.Combine(profile,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(preserved);
        foreach(string name in new[]{"synthetic.sqlite-wal","synthetic.sqlite-shm"})File.WriteAllText(Path.Combine(preserved,name),"fixture");
        await MustFail<InvalidDataException>(()=>{InstallFiles.DeleteOwned(profile,preserved);return Task.CompletedTask;},
            "Owned scratch cleanup refuses SQLite journal state");
        Check(Directory.GetFiles(preserved).Length==2,"Both synthetic SQLite journal markers retained");
        Check(ReleaseCatalog.IsSeries(ToolId.DotNet,"11.0") && !ReleaseCatalog.IsSeries(ToolId.DotNet,"11.0.101") &&
            ReleaseCatalog.UpdateLine(ToolId.Python,"3.14.9")=="3.14" && ReleaseCatalog.UpdateLine(ToolId.Java,"17.0.19")=="17",
            "Supported runtime lines and exact selected patch releases are distinct");
        if(SHA3_256.IsSupported)
        {
            string content=Path.Combine(profile,"synthetic.package");
            File.WriteAllBytes(content,Bytes);
            await PackageTransport.Verify(content,Sample with {Digest="sha3-256:"+Convert.ToHexStringLower(SHA3_256.HashData(Bytes))},cancel);
            await MustFail<InvalidDataException>(()=>PackageTransport.Verify(content,Sample with {Digest="sha3-256:"+Sample.Hash},cancel),
                "SHA-256 cannot be substituted for an upstream SHA3-256 digest");
        }
        await MustFail<IOException>(()=>{PackageTransport.CheckSpace(profile,100,_=>99);return Task.CompletedTask;},"Insufficient space stops setup");
        await Network(profile,cancel);
        await Archive(profile,cancel);
        await HistoryAndRestore(store,cancel);
        await ClientChanges(profile);
        await Paths(profile);
        var compromised=Path.Combine(profile,"unverified.cmd");
        File.WriteAllText(compromised,"@exit /b 38");
        var probe=await SetupInspection.Probe(ToolId.Npm,compromised,Ownership.UserManaged,cancel);
        Check(probe.Status==Health.Damaged,"An unsuccessful npm wrapper is not healthy");
        var home=Path.Combine(profile,"empty-home");
        var summary=SetupInspection.Machine(home,profile);
        Check(!summary.Universal && !summary.Android && !summary.Configuration,"A clean home has no registry requirement");
    }
    static async Task DownloadCleanup(string profile,CancellationToken cancel)
    {
        var store=new InstallStore(profile);
        var downloads=new DownloadCache(store);
        string FileAt(string name)=>Path.Combine(store.Cache,name);
        Directory.CreateDirectory(store.Cache);
        string package=FileAt(Sample.Hash+".package");
        string npm=FileAt(Convert.ToHexStringLower(SHA512.HashData(Bytes))+".tgz");
        string changed=FileAt(Sample.Hash+".tgz");
        string partial=package+".part";
        string other=FileAt("leave-me.package");
        foreach(string path in new[]{package,npm,changed,partial,other})File.WriteAllBytes(path,Bytes);
        var review=await downloads.Preview(cancel);
        Check(review.Items.Length==3 && review.Bytes==3*Bytes.Length && review.Retained==2,
            "Cache preview recognizes complete packages by name and content and retains interrupted transfers");
        using(store.Acquire())await MustFail<InvalidOperationException>(()=>downloads.Clear(review,cancel),
            "Active installation takes precedence over download cleanup");
        await MustFail<InvalidOperationException>(()=>new DownloadCache(new InstallStore(profile,Path.Combine(profile,"other-cache"))).Preview(cancel),
            "External caches are outside the cleanup boundary");
        await MustFail<OperationCanceledException>(()=>downloads.Clear(review,new CancellationToken(true)),
            "Cancelled cleanup keeps downloaded files");
        string late=Path.ChangeExtension(npm,"package");
        File.WriteAllBytes(late,Bytes);
        var previous=File.GetLastWriteTimeUtc(changed);
        File.WriteAllBytes(changed,new byte[Bytes.Length]);
        File.SetLastWriteTimeUtc(changed,previous);
        var cleared=await downloads.Clear(review,cancel);
        Check(cleared.Items.Length==2 && !File.Exists(package) && !File.Exists(npm) &&
            new[]{partial,changed,other,late}.All(File.Exists),
            "Cleanup rechecks content through an exclusive handle and retains later additions or changes");
    }

    static async Task Network(string profile,CancellationToken cancel)
    {
        var cache=Path.Combine(profile,"downloads");
        Directory.CreateDirectory(cache);
        var partial=Path.Combine(cache,Sample.Hash+".package.part");
        File.WriteAllBytes(partial,Bytes[..6]);
        var handler=new ScriptedHandler(req=>
        {
            Check(req.Headers.Range?.Ranges.Single().From==6,"Interrupted download resumes from the actual byte boundary");
            var r=new HttpResponseMessage(HttpStatusCode.PartialContent){Content=new ByteArrayContent(Bytes[6..])};
            r.Content.Headers.ContentRange=new ContentRangeHeaderValue(6,Bytes.Length-1,Bytes.Length);return r;
        });
        var net=new PackageTransport(new HttpClient(handler));
        Task<string> Download(PackageTransport transport,CancellationToken token)=>transport.Download(ToolId.Codex,Sample,cache,null,token);
        var final=await Download(net,cancel);
        Check(File.ReadAllBytes(final).SequenceEqual(Bytes) && !File.Exists(partial),"Resumed transfer must pass the publisher digest");
        await Download(net,cancel);Check(handler.Count==1,"Healthy cached file is rehashed without a network request");
        await DownloadCleanup(Path.Combine(profile,"cleanup"),cancel);
        File.WriteAllBytes(final,new byte[Bytes.Length]);
        await MustFail<InvalidDataException>(()=>Download(new(new(new ScriptedHandler(_=>Reply(new byte[Bytes.Length])))),cancel),
            "Corrupt cache and damaged download rejected");
        Check(!File.Exists(final) && !File.Exists(partial),"Bad download is never promoted");
        File.WriteAllBytes(partial,Bytes[..5]);
        var unsupported=new PackageTransport(new(new ScriptedHandler(_=>Reply(Bytes))));
        Check(File.ReadAllBytes(await Download(unsupported,cancel)).SequenceEqual(Bytes),"Server ignoring range safely restarts download");
        File.Delete(final);
        var proxy=new PackageTransport(new(new ScriptedHandler(_=>new(HttpStatusCode.ProxyAuthenticationRequired))));
        await MustFail<HttpRequestException>(()=>Download(proxy,cancel),"Proxy failure leaves no package");
        var offline=new PackageTransport(new(new ScriptedHandler(_=>throw new HttpRequestException("offline"))));
        await MustFail<HttpRequestException>(()=>Download(offline,cancel),"Offline connection fails after bounded retries");
        var redirect=new PackageTransport(new(new ScriptedHandler(_=>new(HttpStatusCode.Redirect){Headers={Location=new Uri("https://example.com/tool")}})));
        await MustFail<InvalidDataException>(()=>Download(redirect,cancel),"Unexpected download host rejected");
        using var stop=new CancellationTokenSource();stop.Cancel();
        await MustFail<OperationCanceledException>(()=>Download(unsupported,stop.Token),"Download cancellation observed");
        await MustFail<InvalidDataException>(()=>Task.FromResult(PackageTransport.Digest("sha256:abc")),"Empty or short cryptographic digest rejected");
    }
    static async Task Archive(string profile,CancellationToken cancel)
    {
        foreach(string value in new[]{"../bad.exe",@"..\bad.exe",@"\\outside\bad.exe","C:/temp/file","dir/con.txt","dir/space. ","dir/file:stream"})
            await MustFail<InvalidDataException>(()=>Task.FromResult(InstallFiles.Child(profile,value)),"Reject unsafe member "+value);
        string file=Path.Combine(profile,"fixture.zip");
        using(var z=ZipFile.Open(file,ZipArchiveMode.Create))
        {
            using(var f=z.CreateEntry("hello/試験.exe").Open())f.Write(Bytes);
            z.CreateEntry("hello/link").ExternalAttributes=unchecked((int)0xa0000000);
        }
        await MustFail<InvalidDataException>(()=>InstallFiles.Extract(file,Path.Combine(profile,"staging"),PackageFormat.Zip,cancel),
            "ZIP links rejected");
        await MustFail<InvalidDataException>(()=>InstallFiles.Extract(file,Path.Combine(profile,"limits"),PackageFormat.Zip,cancel,2),
            "Extraction expansion limits enforced");
        var cache=Directory.CreateDirectory(Path.Combine(profile,"budget")).FullName;
        var payload=Sample with {Bytes=new FileInfo(file).Length,Digest="sha256:"+await InstallFiles.Hash(file,cancel)};
        var plan=new InstallPlan(new([ToolId.Node]),0,
            [new(ToolId.Node,Requirement.Required,new(ToolId.Node,Health.Missing),
                new(ToolId.Node,"1.0.0","fixture","fixture",PackageFormat.Zip,[payload],""),[],"")],profile);
        var first=await InstallBudget.Measure(plan,cache,cancel);
        Check(first.SizesKnown && first.DownloadBytes==payload.Bytes && first.SavedBytes==0 && first.MinimumBytes<first.WorkingBytes,
            "ZIP estimates distinguish an unknown expansion ratio from a hard disk limit");
        string copy=Path.Combine(cache,payload.Hash+".package");
        File.Copy(file,copy);
        var cached=await InstallBudget.Measure(plan,cache,cancel);
        Check(cached.DownloadBytes==0 && cached.SavedBytes==payload.Bytes && cached.MinimumBytes==cached.WorkingBytes &&
            cached.WorkingBytes==16*1024*1024+8192+Bytes.Length,
            "A verified cached ZIP supplies a measured extraction budget and needs no download");
        File.WriteAllBytes(copy,new byte[new FileInfo(copy).Length]);
        var broken=await InstallBudget.Measure(plan,cache,cancel);
        Check(first==broken,"A corrupted cache entry is included in the replacement download budget");
    }

    static async Task HistoryAndRestore(InstallStore store,CancellationToken cancel)
    {
        store.Change(i=>i.Pins[ToolId.Codex]="0.177.4");
        var pinned=store.Load();
        store.Change(i=>i.Ignored[ToolId.Codex]="0.178.0");
        var engine=new InstallEngine(store,new());
        await MustFail<InvalidOperationException>(()=>engine.Execute(new(new([ToolId.Codex]),pinned.Revision,
            [new(ToolId.Codex,Requirement.Required,new(ToolId.Codex,Health.Missing),
            new(ToolId.Codex,"0.177.4","fixture","fixture",PackageFormat.Zip,[Sample],""),[],"")],pinned.Location),null,cancel),
            "Concurrent inventory changes invalidate a plan");
        using(store.Acquire())await MustFail<InvalidOperationException>(()=>Task.Run(()=>store.Change(_=>{})),"Concurrent writer blocked");
        store.RestoreInventory();
        Check(store.Load().Ignored.Count==0 && store.Load().Pins.Count==1,"Prior encrypted inventory restored");
        var key=Guid.NewGuid();
        string stage=InstallStore.StagePath(pinned.Location,key);
        Directory.CreateDirectory(stage);
        File.WriteAllText(Path.Combine(stage,"abandoned.tmp"),"incomplete");
        var pending=new PendingInstall(Guid.NewGuid(),DateTimeOffset.UtcNow,PlanAction.Install,ToolId.Codex,InstallStage.Staging,
            key,"","0.178.0","OpenAI releases",null,null,pinned.Location,store.Load().Revision);
        File.WriteAllBytes(Path.Combine(store.State,"transaction.dpapi"),Dpapi.Protect(JsonSerializer.SerializeToUtf8Bytes(pending)));
        await MustFail<InvalidOperationException>(()=>new DownloadCache(store).Preview(cancel),
            "An interrupted transaction reserves cached downloads for recovery");
        engine.Recover();
        Check(store.Pending()==null && !Directory.Exists(stage) && store.History().Last().Status==InstallStage.RolledBack,
            "Crash recovery discards only an incomplete transaction");
        string privateDir=InstallStore.VersionPath(pinned.Location,ToolId.Ninja,key);
        Directory.CreateDirectory(privateDir);
        string entry=Path.Combine(privateDir,"ninja.exe");
        File.WriteAllBytes(entry,Bytes);
        string hash=await InstallFiles.Fingerprint(privateDir,cancel);
        var fixture=new InstallReceipt(key,ToolId.Ninja,"1.0",privateDir,"ninja.exe","Fixture","Fixture","Fixture",
            await InstallFiles.Hash(entry,cancel),hash,DateTimeOffset.UtcNow,Tools.Platform,[],[]);
        store.Change(i=>i.Activate(fixture));
        string Retire()
        {
            var removal=pending with { Operation=Guid.NewGuid(),Action=PlanAction.Remove,Id=ToolId.Ninja,
                Previous="1.0",Requested="",PreviousFingerprint=hash,Stage=InstallStage.Installing };
            string path=Path.Combine(pinned.Location,"retired",removal.Operation.ToString("N"));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(Path.Combine(store.State,"transaction.dpapi"),Dpapi.Protect(JsonSerializer.SerializeToUtf8Bytes(removal)));
            Directory.Move(privateDir,path);
            return path;
        }
        string retired=Retire();
        await MustFail<InvalidOperationException>(()=>engine.Remove(key,cancel),"Pending transaction blocks conflicting removal");
        engine.Recover();
        Check(File.Exists(entry) && !Directory.Exists(retired) && store.Load().Selected(ToolId.Ninja)?.Key==key,
            "Crash before removal commit restores the original directory");
        void Forget()=>store.Change(i=>{i.Active.Remove(ToolId.Ninja);i.Versions.Clear();});
        Forget();
        retired=Retire();
        engine.Recover();
        Check(!Directory.Exists(retired) && !Directory.Exists(privateDir) && store.Pending()==null,
            "Crash after removal commit completes only the reviewed operation");
        Directory.CreateDirectory(privateDir);
        File.WriteAllBytes(entry,Bytes);
        retired=Retire();
        string later=Path.Combine(retired,"later.txt");
        File.WriteAllText(later,"keep this");
        engine.Recover();
        Check(File.Exists(later) && store.History().Last().Status==InstallStage.RecoveryRequired,
            "Post-commit file changes are preserved for review");
        var history=store.History().First();
        string[] sources=["Python Software Foundation","Go releases","SQLite","Microsoft .NET","Google Android CLI",
            "Google Dart archive","Microsoft Visual Studio Installer","Rust project • signed stable channel"];
        var labels=EngineeringTable.Installation(sources.Select(s=>history with {Source=s}),[]);
        Check(labels.Rows.Select(r=>r[7]).SequenceEqual(sources),"History preserves publisher evidence for managed and external sources");
        const string privateMarker="sk-fake-local-only-123";
        foreach(string ext in new[]{".csv",".txt",".json",".html"})
        {
            var report=EngineeringTable.Installation([history with {Proof=privateMarker,Previous=privateMarker,Source=privateMarker,Recovery=privateMarker}],
                [new(ToolId.Codex,Health.Damaged,privateMarker,store.Root,Ownership.UserManaged,privateMarker)]);
            string text=report.Render(ext);
            Check(!text.Contains(store.Root) && !text.Contains(privateMarker) && text.Contains("Codex"),"Sanitized installation report "+ext);
        }
        var invalid=Path.Combine(store.Root,"broken");
        var broken=new InstallStore(invalid);
        Directory.CreateDirectory(broken.State);
        File.WriteAllBytes(broken.Inventory,Bytes);
        await MustFail<CryptographicException>(()=>Task.FromResult(broken.Load()),"Damaged encrypted inventory rejected");
        Check(File.ReadAllBytes(broken.Inventory).SequenceEqual(Bytes),"A corrupt inventory is never silently replaced");
    }
    static async Task ClientChanges(string root)
    {
        var path=Path.Combine(root,"synthetic-editor.json");
        var client=new ClientInstallation(ClientKind.Zed,"Isolated editor","","",path,"","");
        if(AcpClients.Running(client.Kind))return;
        var endpoint=new AcpEndpoint(Path.Combine(root,"adapter.js"),Path.Combine(root,"node.exe"),null);
        const string before="{\n// keep this comment\n\"editor\":1,\"agent_servers\":{\"other\":{\"command\":\"other\"}}}";
        File.WriteAllText(path,before,new UTF8Encoding(true));
        var preview=AcpClients.Preview(client,endpoint);
        AcpClients.Apply(preview);
        Check(AcpClients.Preview(client,endpoint).Inserted=="" && File.ReadAllText(path).Contains("// keep this comment"),"Idempotent editor configuration with JSON comments");
        File.WriteAllText(path,File.ReadAllText(path).Replace("\"editor\":1","\"editor\":2"),new UTF8Encoding(true));
        AcpClients.Restore(client);
        Check(File.ReadAllText(path)==before.Replace("\"editor\":1","\"editor\":2") && File.ReadAllBytes(path).AsSpan().StartsWith(Encoding.UTF8.Preamble),
            "Selective IDE restore keeps unrelated changes and BOM");
        var conflict=AcpClients.Preview(client,endpoint);
        File.AppendAllText(path,"\n");
        await MustFail<InvalidOperationException>(()=>{AcpClients.Apply(conflict);return Task.CompletedTask;},"Concurrent IDE edit detected");
        File.Delete(path);
        AcpClients.Apply(AcpClients.Preview(client,endpoint));
        AcpClients.Restore(client);
        Check(!File.Exists(path),"New IDE settings restore to absence");
        const string prefix="// Syntax example { 日本語 }\n{\"format_on_save\":\"on\"}";
        File.WriteAllText(path,prefix);
        AcpClients.Apply(AcpClients.Preview(client,endpoint));
        Check(File.ReadAllText(path).StartsWith("// Syntax example { 日本語 }\n{") && AcpClients.Preview(client,endpoint).Inserted=="",
            "A brace in a leading JSONC comment cannot hide the IDE entry");
        AcpClients.Restore(client);
        Check(File.ReadAllText(path)==prefix,"Restoring the editor preserves leading comments exactly");
        await MustFail<InvalidDataException>(()=>Task.FromResult(AcpProtocol.Parse(JsonSerializer.Deserialize<JsonElement>(
            "{\"jsonrpc\":\"2.0\",\"result\":{\"protocolVersion\":9}}"),"2.16.0",0,1)),"Unsupported ACP handshake rejected");
    }
    static async Task Paths(string root)
    {
        string raw=@"%SystemRoot%\System32;C:\Test Folder;C:\Another";
        var kind=RegistryValueKind.ExpandString;
        var plan=UserPath.Prepare(ToolId.Node,"node.exe",root,raw,kind,true,false);
        Check(plan.After==raw+";"+root && plan.Kind==kind,"Append preserves registry type and environment expansion");
        Check(!UserPath.Prepare(ToolId.Node,"node.exe",root,plan.After,kind,true,false).Changed,"Registration prevents duplicate entries");
        var removed=UserPath.Prepare(ToolId.Node,"node.exe",root,plan.After+@";C:\Later",kind,true,true);
        Check(removed.After==raw+@";C:\Later","Selective PATH removal keeps later edits");
        await MustFail<InvalidOperationException>(()=>Task.FromResult(UserPath.Prepare(ToolId.Node,"node.exe",root,raw,kind,true,true)),
            "No removal without the exact registered directory");
    }
}
