using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;

namespace Cog;

public static class SetupMessages
{
    // Do not surface arbitrary process output, paths, response bodies, URLs or proxy details.
    public static string Describe(Exception e)=>e switch
    {
        OperationCanceledException=>"Cancelled. Retry to resume supported downloads.",
        HttpRequestException http when (int?)http.StatusCode==407=>"The proxy requires authorization. Check the Windows proxy settings and retry.",
        HttpRequestException http when http.StatusCode!=null=>$"The publisher returned HTTP {(int)http.StatusCode}. Retry or choose another release.",
        HttpRequestException=>"Could not reach the publisher. Check connectivity, proxy and clock settings.",
        TimeoutException=>"The operation timed out. Check connectivity or retry the runtime test.",
        CryptographicException=>"Windows could not verify the protected state or signature. Review recovery options.",
        UnauthorizedAccessException=>"Access denied. Choose a writable local folder and retry.",
        InvalidDataException or InstallFailure or InvalidOperationException or NotSupportedException when
            e.TargetSite?.DeclaringType?.Assembly==typeof(SetupMessages).Assembly => e.Message,
        IOException when e.Message.StartsWith("Insufficient disk space")=>e.Message,
        IOException=>"A required file could not be read or written. Check available space, permissions and files in use.",
        _=>"Verification could not be completed. Refresh discovery and retry with a supported release."
    };
}
public sealed record InstallOutcome(InstallStage Status,string Message,int Completed);
public sealed class InstallEngine(InstallStore store,PackageTransport transport)
{
    public static bool InUse(InstallReceipt receipt)
    {
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){Path.GetFileNameWithoutExtension(receipt.FullName)};
        if(receipt.Id is ToolId.Codex or ToolId.Acp or ToolId.Node or ToolId.Npm)
            names.UnionWith(["codex","codex-code-mode-host","codex-exec-server","codex-windows-sandbox-service","node","codex-acp"]);
        foreach(string name in names)
            foreach(var p in Process.GetProcessesByName(name))
                using(p)try
                {
                    if(p.MainModule?.FileName is {} file && file.StartsWith(receipt.Directory+"\\",StringComparison.OrdinalIgnoreCase))return true;
                }
                catch(InvalidOperationException){}
                catch(System.ComponentModel.Win32Exception){if(name=="codex")return true;}
        return false;
    }
    static void CheckActive(InstallIndex index,ToolId id)
    {
        if(index.Selected(id) is {} prior && InUse(prior))
            throw new InvalidOperationException("The selected version is in use. Keep working and retry after that session ends.");
    }
    public async Task<InstallOutcome> Execute(InstallPlan plan,IProgress<InstallProgress>? progress,CancellationToken cancel)
    {
        if(!plan.Allowed)throw new InvalidOperationException("Resolve the blocked dependencies before installing.");
        if(plan.Changes.Length==0)return new(InstallStage.Completed,"All selected requirements are already satisfied. No changes were made.",0);
        using var guard=store.Acquire();
        var index=store.Load();
        if(index.Revision!=plan.Revision || index.Location!=plan.RuntimeRoot || store.Pending()!=null)
            throw new InvalidOperationException("The installation plan changed or an interrupted operation needs recovery. Refresh first.");
        var changes=plan.Changes;
        var packages=changes.SelectMany(p=>p.Release!.Files).DistinctBy(f=>f.Hash).ToArray();
        long bytes=packages.Where(f=>!File.Exists(Path.Combine(store.Cache,f.Hash+(f.NpmLocation!=null?".tgz":".package"))))
            .Sum(f=>f.Bytes??16_777_216L);
        bool sameDrive=Discovery.Paths.Equals(Path.GetPathRoot(index.Location),Path.GetPathRoot(store.Cache));
        PackageTransport.CheckSpace(store.Cache,bytes);
        PackageTransport.CheckSpace(index.Location,plan.DiskEstimate-plan.KnownBytes+(sameDrive?bytes:0));
        int completed=0;
        foreach(var entry in changes)
        {
            var release=entry.Release!;
            var id=entry.Id;
            var key=Guid.NewGuid();
            var start=DateTimeOffset.UtcNow;
            var transaction=new PendingInstall(Guid.NewGuid(),start,plan.Request.Action,id,InstallStage.Planning,key,
                entry.Current.Version,release.Version,release.Source,entry.Current.Path,index.Selected(id)?.TreeHash,index.Location,
                index.Revision,release.Format is PackageFormat.WinGet or PackageFormat.Setup);
            string stage=InstallStore.StagePath(index.Location,key);
            string folder=InstallStore.VersionPath(index.Location,id,key);
            string evidence=string.Join(", ",release.Files.Select(f=>f.Proof).Distinct());
            bool externalStarted=false,committed=false;
            void At(InstallStage state,string message)
            {
                transaction=transaction with { Stage=state };
                store.Record(transaction);
                progress?.Report(new(id,state,message));
            }
            try
            {
                At(InstallStage.Discovery,"Checking installation ownership and active processes");
                cancel.ThrowIfCancellationRequested();
                CheckActive(index,id);
                At(InstallStage.Planning,"Preparing "+id.Label()+" "+release.Version);
                if(release.Format==PackageFormat.WinGet)
                {
                    if(id==ToolId.Codex && CodexProcesses.Snapshot().Any(p=>p.Role is ProcessRole.Cli or ProcessRole.Unclassified))
                        throw new InvalidOperationException("A Codex session is active. The external update has been deferred.");
                    At(InstallStage.Installing,"WinGet manages download, verification and installation. Finish any Windows prompts.");
                    externalStarted=true;
                    await External(entry,index,cancel);
                    At(InstallStage.Validating,"Checking package registration and runtime");
                    evidence="WinGet package verification + local registration";
                    if(!await WindowsPackages.Registered(release,cancel))
                        throw new InstallFailure("WinGet did not confirm the requested version. Verify it in Installed apps.",-1);
                    await VerifyExternal(id,cancel);
                    committed=true;
                }
                else
                {
                    At(InstallStage.Downloading,"Downloading verified publisher packages");
                    var archives=new string[release.Files.Length];
                    for(int i=0;i<release.Files.Length;i++)
                        archives[i]=await transport.Download(id,release.Files[i],store.Cache,progress,cancel);
                    At(InstallStage.Verifying,evidence);
                    if(release.Format==PackageFormat.Setup)
                    {
                        At(InstallStage.Staging,"The verified setup is ready for handoff.");
                        var setup=Path.Combine(store.Cache,"COG-"+release.Version+"-"+key.ToString("N")+".exe");
                        File.Copy(archives.Single(),setup,false);
                        await PackageTransport.Verify(setup,release.Files.Single(),cancel);
                        Finish(transaction,InstallStage.PartiallyCompleted,evidence,null,"Setup is ready. Close COG to hand off to the installer, then reopen and verify.",false);
                        return new(InstallStage.PartiallyCompleted,setup,completed);
                    }
                    At(InstallStage.Staging,"Checking archive paths and preparing a new private version");
                    string? cli=entry.ExternalCodex=="@active"?index.Executable(ToolId.Codex):entry.ExternalCodex;
                    if(entry.ExternalCodex!=null && !Discovery.ValidFile(cli))
                        throw new InvalidOperationException("The shared Codex CLI is no longer available. Refresh the plan.");
                    var relative=await RuntimeInstaller.Stage(release,archives,stage,index,cli!=null,cancel);
                    cancel.ThrowIfCancellationRequested();
                    At(InstallStage.Installing,"Moving the verified files into their own version directory");
                    InstallFiles.DirectorySafe(Path.GetDirectoryName(folder)!);
                    Directory.Move(stage,folder);
                    At(InstallStage.Configuring,"Selecting the private entry point for validation");
                    string program=InstallFiles.Child(folder,relative);
                    At(InstallStage.Validating,"Running the selected runtime in an isolated environment");
                    var caps=await RuntimeInstaller.Verify(id,program,release.Version,index,cli,cancel);
                    var receipt=new InstallReceipt(key,id,release.Version,folder,relative,release.Source,release.PackageId,
                        evidence,await InstallFiles.Hash(program,cancel),await InstallFiles.Fingerprint(folder,cancel),
                        DateTimeOffset.UtcNow,Tools.Platform,entry.Dependencies,caps,cli,cli==null?release.SuppliedCodex:null);
                    cancel.ThrowIfCancellationRequested();
                    At(InstallStage.Activating,"Rechecking running programs before switching the active version");
                    CheckActive(index,id);
                    index.Activate(receipt);
                    store.Save(index);
                    committed=true;
                }
                completed++;
                Finish(transaction,InstallStage.Completed,evidence,0,externalStarted?"Use the package manager for changes.":"Earlier private versions retained.",true);
                progress?.Report(new(id,InstallStage.Completed,id.Label()+" "+release.Version+" verified"));
            }
            catch(Exception e)
            {
                var status=cancel.IsCancellationRequested?InstallStage.Cancelled:InstallStage.Failed;
                string note=SetupMessages.Describe(e);
                try
                {
                    if(externalStarted || committed)
                    {
                        status=InstallStage.RecoveryRequired;
                        note+=" Check the installed version before retrying.";
                    }
                    else if(Directory.Exists(stage)||Directory.Exists(folder))
                    {
                        At(InstallStage.RollingBack,"Discarding this unactivated version");
                        Discard(transaction);
                        At(InstallStage.RolledBack,"Previous selection retained");
                        note+=" The previous selection was preserved.";
                    }
                    Finish(transaction,status,evidence,(e as InstallFailure)?.ExitCode,
                        status==InstallStage.RecoveryRequired?"Review the installed version.":"Retry or resume the verified download.",committed);
                }
                catch
                {
                    status=InstallStage.RecoveryRequired;
                    note="Recovery is required before installing again. The interrupted transaction is recorded.";
                }
                progress?.Report(new(id,status,note));
                return new(completed>0 && status!=InstallStage.RecoveryRequired?InstallStage.PartiallyCompleted:status,
                    $"{id.Label()}  ·  {note}",completed);
            }
        }
        return new(InstallStage.Completed,$"Verified {completed} component(s). You can sign in or choose a project.",completed);
    }
    static async Task External(PlanEntry entry,InstallIndex index,CancellationToken cancel)
    {
        int exit=await WindowsPackages.Run(entry,entry.Current.Working,cancel);
        if(exit!=0)throw new InstallFailure("The package manager did not finish. Check its window or Installed apps.",exit);
        if(entry.Id!=ToolId.Android)return;
        var cli=SetupInspection.FindSystem(ToolId.Android)??throw new InvalidOperationException("Android CLI is unavailable after setup.");
        string location=Environment.GetEnvironmentVariable("ANDROID_HOME")??Path.Combine(index.Location,"AndroidSDK");
        if(!Path.IsPathFullyQualified(location))throw new InvalidOperationException("Check the selected Android SDK folder.");
        foreach(var component in new[]{"cmdline-tools;latest","platform-tools"})
        {
            var info=Processes.StartInfo(cli,"--sdk="+location,"sdk","install","--no-downgrade",component);
            if(index.Executable(ToolId.Java) is {} java)info.Environment["JAVA_HOME"]=Path.GetDirectoryName(Path.GetDirectoryName(java)!);
            int status=await WindowsPackages.Handoff(info,cancel);
            if(status!=0)throw new InstallFailure("The Android SDK manager could not verify "+component+".",status);
        }
        if(!File.Exists(Path.Combine(location,"cmdline-tools","latest","bin","sdkmanager.bat")) ||
            !File.Exists(Path.Combine(location,"platform-tools","adb.exe")))throw new InvalidDataException("Required Android SDK components remain missing.");
    }
    static async Task VerifyExternal(ToolId id,CancellationToken token)
    {
        var path=SetupInspection.FindSystem(id);
        if(path==null)throw new InvalidOperationException("The package was registered but its launcher has not been found. Refresh after setup.");
        var status=await SetupInspection.Probe(id,path,Ownership.PackageManager,token);
        if(!status.Working)throw new InvalidOperationException("The installer ran but runtime validation was unsuccessful. Review the selected version.");
    }
    static void Discard(PendingInstall item)
    {
        foreach(string folder in new[]{InstallStore.StagePath(item.RuntimeRoot,item.Key),InstallStore.VersionPath(item.RuntimeRoot,item.Id,item.Key)})
            InstallFiles.DeleteOwned(Path.GetDirectoryName(folder)!,folder);
    }
    void Finish(PendingInstall item,InstallStage status,string proof,int? exit,string recovery,bool committed)
    {
        store.Append(new(item.Operation,item.Started,item.Id,item.Action,item.Previous,item.Requested,
            committed?item.Requested:item.Previous,item.Source,proof,Math.Round((DateTimeOffset.UtcNow-item.Started).TotalSeconds,2),exit,status,recovery));
        store.ClearPending();
    }
    public string Recover()
    {
        using var guard=store.Acquire();
        if(store.Pending() is not {} item)return "No interrupted installation.";
        var index=store.Load();
        bool committed=index.Versions.Any(r=>r.Key==item.Key);
        if(!committed && !item.External && item.Action is PlanAction.Install or PlanAction.Update or PlanAction.Repair)Discard(item);
        var status=committed?InstallStage.Completed:item.External?InstallStage.RecoveryRequired:InstallStage.RolledBack;
        string action=committed?"Activation was committed. Verify the selected runtime.":item.External?
            "Review the external installer in Windows. COG has not reverted a system change.":
            "Discarded the unactivated version. Earlier installations were preserved. Retry to resume cached downloads.";
        Finish(item,status,"Recovered transaction",null,action,committed);
        return action;
    }
    public async Task VerifyReceipt(InstallReceipt receipt,InstallIndex index,CancellationToken token)
    {
        if(!File.Exists(receipt.FullName) || receipt.Fingerprint!=await InstallFiles.Hash(receipt.FullName,token) ||
            receipt.TreeHash!=await InstallFiles.Fingerprint(receipt.Directory,token))
            throw new InvalidDataException("The private installation has missing or changed files. Select Repair.");
        await RuntimeInstaller.Verify(receipt.Id,receipt.FullName,receipt.Version,index,receipt.ExternalCodex,token);
    }
    public async Task Restore(Guid key,CancellationToken token)
    {
        using var guard=store.Acquire();
        var index=store.Load();
        var prior=index.Versions.Single(r=>r.Key==key);
        var current=index.Selected(prior.Id);
        var now=DateTimeOffset.UtcNow;
        await VerifyReceipt(prior,index,token);
        CheckActive(index,prior.Id);token.ThrowIfCancellationRequested();
        index.Activate(prior);store.Save(index);
        store.Append(new(Guid.NewGuid(),now,prior.Id,PlanAction.Restore,current?.Version??"",prior.Version,prior.Version,prior.Publisher,
            "Receipt SHA-256 + runtime",Math.Round((DateTimeOffset.UtcNow-now).TotalSeconds,2),0,InstallStage.RolledBack,"Previous selection retained."));
    }
    public async Task Remove(Guid key,CancellationToken token)
    {
        using var guard=store.Acquire();
        var index=store.Load();
        var old=index.Versions.Single(r=>r.Key==key);
        var now=DateTimeOffset.UtcNow;
        if(index.Registered.Values.Any(p=>p.StartsWith(old.Directory+"\\",StringComparison.OrdinalIgnoreCase)) ||
            index.Versions.Any(r=>r.Key!=key && (r.ExternalCodex?.StartsWith(old.Directory+"\\",StringComparison.OrdinalIgnoreCase)==true ||
            index.Selected(old.Id)?.Key==key && r.Dependencies.Contains(old.Id))) ||
            index.AcpCodex?.StartsWith(old.Directory+"\\",StringComparison.OrdinalIgnoreCase)==true)
            throw new InvalidOperationException("This version is referenced by a dependency or PATH entry. Change that selection first.");
        if(Directory.Exists(old.Directory) && old.TreeHash!=await InstallFiles.Fingerprint(old.Directory,token))
            throw new InvalidOperationException("The private folder contains changes. Removal stopped to preserve those files.");
        if(InUse(old))throw new InvalidOperationException("This version is in use. Close its sessions before removing it.");
        token.ThrowIfCancellationRequested();
        InstallFiles.DeleteOwned(InstallStore.ReceiptPath(old),old.Directory);
        index.Versions.RemoveAll(r=>r.Key==key);
        if(index.Active.GetValueOrDefault(old.Id)==key)index.Active.Remove(old.Id);
        store.Save(index);
        store.Append(new(Guid.NewGuid(),now,old.Id,PlanAction.Remove,old.Version,"","",old.Publisher,"Receipt SHA-256",
            Math.Round((DateTimeOffset.UtcNow-now).TotalSeconds,2),0,InstallStage.Completed,"Reinstall the published version to recover."));
    }
}
