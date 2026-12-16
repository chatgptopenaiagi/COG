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
public sealed record InstallOutcome(InstallStage Status,string Message,int Completed,string? SetupPath=null);
public sealed class InstallEngine(InstallStore store,PackageTransport transport)
{
    public static bool InUse(InstallReceipt receipt)
    {
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){Path.GetFileNameWithoutExtension(receipt.FullName)};
        foreach(string companion in receipt.Companions.Keys.Where(n=>n.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)))
            names.Add(Path.GetFileNameWithoutExtension(companion));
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
    // A package can be running through a separate Node.js, JVM or shell.
    // Evaluate the directory match inside the read-only Windows query. No
    // process arguments are returned, recorded, or interpolated as code.
    const string InterpreterCheck="""
        $ErrorActionPreference='Stop'
        try {
            $root=$env:COG_CHECK_ROOT
            $filter="Name='node.exe' OR Name='node64.exe' OR Name='java.exe' OR Name='javaw.exe' OR Name='dart.exe' OR Name='cmd.exe' OR Name='pwsh.exe' OR Name='powershell.exe'"
            foreach ($hostProcess in (Get-CimInstance -ClassName Win32_Process -Filter $filter -Property ProcessId,CommandLine)) {
                if ($hostProcess.ProcessId -eq $PID -or !$hostProcess.CommandLine) {continue}
                if ($hostProcess.CommandLine.Replace('/','\').IndexOf($root,[StringComparison]::OrdinalIgnoreCase) -ge 0) {exit 17}
            }
            exit 0
        } catch {exit 18}
        """;
    public static async Task<bool> IsRunning(InstallReceipt receipt,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if(InUse(receipt))return true;
        if(receipt.FullName.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return false;
        var probe=Processes.StartInfo(Processes.WindowsPowerShell,"-NoLogo","-NoProfile","-NonInteractive","-Command",InterpreterCheck);
        ToolActivation.Minimal(probe);
        probe.WorkingDirectory=Environment.SystemDirectory;
        probe.Environment["COG_CHECK_ROOT"]=Path.TrimEndingDirectorySeparator(receipt.Directory)+"\\";
        var result=await Processes.Run(probe,15,cancel,1024,false);
        cancel.ThrowIfCancellationRequested();
        if(result.TimedOut || result.ExitCode is not (0 or 17))
            throw new InvalidOperationException("Windows could not confirm whether the script package is running. Close its sessions and retry.");
        return result.ExitCode==17;
    }
    static async Task CheckActive(InstallIndex index,ToolId id,CancellationToken cancel)
    {
        if(index.Selected(id) is {} prior && await IsRunning(prior,cancel))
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
        if(changes.Any(e=>e.Release!.Format==PackageFormat.Setup && (e.Id!=ToolId.Cog || e!=changes[^1])))
            throw new InvalidOperationException("The COG installer can only run after all other components. Refresh the plan.");
        progress?.Report(new(changes[0].Id,InstallStage.Planning,"Checking local packages and available disk space"));
        var budget=await InstallBudget.Measure(plan,store.Cache,cancel);
        budget.Check(store.Cache,index.Location);
        int completed=0;
        foreach(var entry in changes)
        {
            var release=entry.Release!;
            var id=entry.Id;
            var key=Guid.NewGuid();
            var start=DateTimeOffset.UtcNow;
            var transaction=new PendingInstall(Guid.NewGuid(),start,plan.Request.Action,id,InstallStage.Planning,key,
                entry.Current.Version,release.Version,release.Source,entry.Current.Path,index.Selected(id)?.TreeHash,index.Location,
                index.Revision,release.Format is PackageFormat.WinGet or PackageFormat.Setup or PackageFormat.BuildTools);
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
                await CheckActive(index,id,cancel);
                At(InstallStage.Planning,"Preparing "+id.Label()+" "+release.Version);
                if(release.Format==PackageFormat.WinGet)
                {
                    if(WindowsPackages.BlocksUpdate(id,CodexProcesses.Snapshot()))
                        throw new InvalidOperationException("A Codex session is active. The external update has been deferred.");
                    At(InstallStage.Installing,"WinGet manages download, verification and installation. Finish any Windows prompts.");
                    externalStarted=true;
                    int exit=await WindowsPackages.Run(entry,entry.Current.Working,cancel);
                    if(exit!=0)throw new InstallFailure("The package manager did not finish. Check its window or Installed apps.",exit);
                    At(InstallStage.Validating,"Checking package registration and runtime");
                    evidence="WinGet package verification + local registration";
                    if(!await WindowsPackages.Registered(release,cancel))
                        throw new InstallFailure("WinGet did not confirm the requested version. Verify it in Installed apps.",-1);
                    await VerifyExternal(release,cancel);
                    committed=true;
                }
                else if(release.Format==PackageFormat.BuildTools)
                {
                    if(release.Files.Length>0)At(InstallStage.Downloading,"Downloading the Microsoft Build Tools bootstrapper");
                    string? package=release.Files.Length==0?null:await transport.Download(id,release.Files.Single(),store.Cache,progress,cancel);
                    evidence="Microsoft Authenticode, registered Visual Studio instance, MSBuild, MSVC and SDK checks";
                    At(InstallStage.Verifying,evidence);
                    await VisualStudioPackages.Install(entry,package,store.Cache,()=>
                    {
                        At(InstallStage.Installing,"Review and complete Visual Studio Installer. Recovery is controlled by Microsoft.");
                        externalStarted=true;
                    },cancel);
                    At(InstallStage.Validating,"Visual Studio and the C++ workload were detected. Use the Test Lab to compile.");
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
                        await CheckInstaller(setup,release,cancel);
                        Finish(transaction,InstallStage.PartiallyCompleted,evidence,null,"Setup is ready. Close COG to hand off to the installer, then reopen and verify.",false);
                        return new(InstallStage.PartiallyCompleted,"COG setup is ready for review.",completed,setup);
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
                    if(id==ToolId.Python)await RuntimeInstaller.ConfigurePython(program,cancel);
                    At(InstallStage.Validating,"Running the selected runtime in an isolated environment");
                    var caps=await RuntimeInstaller.Verify(id,program,release.Version,index,cli,cancel,
                        option=>At(InstallStage.Validating,"First Codex "+option+" check timed out. Retrying once with a 60-second limit."),
                        release.CodexRange);
                    var receipt=new InstallReceipt(key,id,release.Version,folder,relative,release.Source,release.PackageId,
                        evidence,await InstallFiles.Hash(program,cancel),await InstallFiles.Fingerprint(folder,cancel),
                        DateTimeOffset.UtcNow,Tools.Platform,entry.Dependencies,caps,cli,cli==null?release.SuppliedCodex:null)
                        {Companions=await RuntimeInstaller.Companions(id,folder,program,cancel),
                            NodeRanges=release.NodeRanges??[],CodexRange=release.CodexRange};
                    await CheckDependents(receipt,plan,cancel);
                    cancel.ThrowIfCancellationRequested();
                    At(InstallStage.Activating,"Rechecking running programs before switching the active version");
                    await CheckActive(index,id,cancel);
                    cancel.ThrowIfCancellationRequested();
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
                var failedAt=transaction.Stage;
                string note=failedAt+"  •  "+SetupMessages.Describe(e);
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
                        status==InstallStage.RecoveryRequired?"Review the installed version.":$"{failedAt} ({e.GetType().Name}). Retry or resume the verified download.",committed);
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

    public static async Task CheckInstaller(string path,PackageRelease release,CancellationToken cancel)
    {
        if(release.Id!=ToolId.Cog || release.Format!=PackageFormat.Setup || release.PackageId!="chatgptopenaiagi/COG" ||
            release.Files is not [var file] || file.Name!="COG-Setup-"+release.Version+"-win-x64.exe")
            throw new InvalidDataException("Unexpected installer identity. Review the release in Updates.");
        InstallFiles.NoLink(path);
        await PackageTransport.Verify(path,file,cancel);
        var info=FileVersionInfo.GetVersionInfo(path);
        if(info.ProductName?.Trim()!="COG Adaptive Guardian" || info.ProductVersion?.Trim()!=release.Version)
            throw new InvalidDataException("The installer product or version differs from the release. Handoff stopped.");
    }

    static async Task VerifyExternal(PackageRelease release,CancellationToken token)
    {
        var id=release.Id;
        // A previous executable can still be first on PATH after a package
        // manager install. Its successful --version is not installation proof.
        foreach(string path in SetupInspection.Locations(id).Where(Discovery.ValidFile).Distinct(Discovery.Paths).Take(32))
        {
            token.ThrowIfCancellationRequested();
            if(!LauncherIdentity.CanProbe(id,path))continue;
            var status=await SetupInspection.Probe(id,path,Ownership.PackageManager,token);
            if(status.Working && WindowsPackages.MatchesRuntime(id,release.Version,status.Version))return;
            if(id==ToolId.DotNet && status.Working)
            {
                var probe=Processes.StartInfo(path,"--list-sdks");
                ToolActivation.Minimal(probe);
                probe.WorkingDirectory=Environment.SystemDirectory;
                var listed=await Processes.Run(probe,15,token);
                if(listed.ExitCode==0 && listed.StandardOutput.Split('\n').Any(line=>
                    line.StartsWith(release.Version+" [",StringComparison.Ordinal)))return;
            }
        }
        throw new InvalidOperationException("WinGet registered the package but the requested runtime could not be verified. Select the installed program and verify it before use.");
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
        if(item.Action==PlanAction.Remove)return RecoverRemoval(item,index);
        bool committed=index.Active.GetValueOrDefault(item.Id)==item.Key;
        if(!committed && !item.External && item.Action is PlanAction.Install or PlanAction.Update or PlanAction.Repair)Discard(item);
        var status=committed?InstallStage.Completed:item.External?InstallStage.RecoveryRequired:InstallStage.RolledBack;
        string action=committed?"Activation was committed. Verify the selected runtime.":item.External?
            "Review the external installer in Windows. COG has not reverted a system change.":
            item.Action==PlanAction.Restore?"The previous active version was preserved. Retry the restore.":
            "Discarded the unactivated version. Earlier installations were preserved. Retry to resume cached downloads.";
        Finish(item,status,"Recovered transaction",null,action,committed);
        return action;
    }
    async Task CheckDependents(InstallReceipt next,InstallPlan? plan,CancellationToken token)
    {
        if(next.Id is not (ToolId.Node or ToolId.Git or ToolId.Java))return;
        // A trial selection exists in memory only. Do not switch a working
        // runtime before checking the packages depending on the new version.
        var trial=store.Load();
        trial.Activate(next);
        foreach(var item in trial.Versions.Where(r=>r.Runtime==next.Id && trial.Selected(r.Id)?.Key==r.Key))
        {
            var decision=plan?.Entries.FirstOrDefault(e=>e.Id==item.Id);
            if(decision?.Changes==true)continue;
            if(!item.Accepts(next.Version))
                throw new InvalidOperationException("The selected runtime is not compatible with "+item.Id.Label()+". Review both versions.");
            // Only execute a dependent when it is included in the approved
            // plan. A broken unrelated package must not prevent a repair.
            if(decision?.Current.MissingRuntime==next.Id || decision?.Current.Working==true)
                await VerifyReceipt(item,trial,token,useOverride:true);
        }
    }
    public async Task VerifyReceipt(InstallReceipt receipt,InstallIndex index,CancellationToken token,bool useOverride=false)
    {
        if(!File.Exists(receipt.FullName) || receipt.Fingerprint!=await InstallFiles.Hash(receipt.FullName,token) ||
            receipt.TreeHash!=await InstallFiles.Fingerprint(receipt.Directory,token))
            throw new InvalidDataException("The private installation has missing or changed files. Select Repair.");
        string? selected=useOverride && receipt.Id==ToolId.Acp?index.AcpCodex:null;
        await RuntimeInstaller.Verify(receipt.Id,receipt.FullName,receipt.Version,index,selected??receipt.ExternalCodex,token,
            requiredCodexRange:selected==null?receipt.CodexRange:null);
    }
    public async Task Restore(Guid key,CancellationToken token)
    {
        using var guard=store.Acquire();
        if(store.Pending()!=null)throw new InvalidOperationException("Review the interrupted operation before changing versions.");
        var index=store.Load();
        var prior=index.Versions.Single(r=>r.Key==key);
        var current=index.Selected(prior.Id);
        var now=DateTimeOffset.UtcNow;
        await VerifyReceipt(prior,index,token);
        await CheckDependents(prior,null,token);
        await CheckActive(index,prior.Id,token);token.ThrowIfCancellationRequested();
        var item=new PendingInstall(Guid.NewGuid(),now,PlanAction.Restore,prior.Id,InstallStage.Activating,key,
            current?.Version??"",prior.Version,prior.Publisher,current?.FullName,current?.TreeHash,index.Location,index.Revision);
        store.Record(item);
        index.Activate(prior);store.Save(index);
        Finish(item,InstallStage.RolledBack,"Receipt SHA-256 + runtime",0,"Previous selection retained.",true);
    }
    static string Retired(PendingInstall item)=>Path.Combine(item.RuntimeRoot,"retired",item.Operation.ToString("N"));
    string RecoverRemoval(PendingInstall item,InstallIndex index)
    {
        string folder=InstallStore.VersionPath(item.RuntimeRoot,item.Id,item.Key),retired=Retired(item);
        bool committed=!index.Versions.Any(r=>r.Key==item.Key);
        if(Directory.Exists(retired))
        {
            InstallFiles.DirectorySafe(retired);
            if(!committed)
            {
                if(Directory.Exists(folder) || !index.Versions.Any(r=>r.Key==item.Key && Discovery.Paths.Equals(r.Directory,folder)))
                    throw new InvalidOperationException("The private location changed during removal. Preserve both folders and inspect the installation records.");
                InstallFiles.DirectorySafe(Path.GetDirectoryName(folder)!);
                Directory.Move(retired,folder);
            }
            else if(InstallFiles.Fingerprint(retired,CancellationToken.None).GetAwaiter().GetResult()==item.PreviousFingerprint)
                InstallFiles.DeleteOwned(Path.GetDirectoryName(retired)!,retired);
            else
            {
                const string warning="Removal was committed. Changed or partially removed files were kept in the retired folder for manual review.";
                Finish(item,InstallStage.RecoveryRequired,"Receipt SHA-256",null,warning,true);
                return warning;
            }
        }
        string message=committed?"Finished removing the selected private version.":"Removal rolled back. The previous installation record is still active.";
        Finish(item,committed?InstallStage.Completed:InstallStage.RolledBack,"Receipt SHA-256",null,message,committed);
        return message;
    }
    public async Task Remove(Guid key,CancellationToken token)
    {
        using var guard=store.Acquire();
        if(store.Pending()!=null)throw new InvalidOperationException("Review the interrupted operation before removing a version.");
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
        if(await IsRunning(old,token))throw new InvalidOperationException("This version is in use. Close its sessions before removing it.");
        token.ThrowIfCancellationRequested();
        string runtimeRoot=Path.GetDirectoryName(InstallStore.ReceiptPath(old))!;
        var item=new PendingInstall(Guid.NewGuid(),now,PlanAction.Remove,old.Id,InstallStage.Installing,key,
            old.Version,"",old.Publisher,old.FullName,old.TreeHash,runtimeRoot,index.Revision);
        string retired=Retired(item);
        InstallFiles.DirectorySafe(Path.GetDirectoryName(retired)!);
        if(Directory.Exists(retired))throw new InvalidOperationException("The temporary removal folder is occupied.");
        if(Directory.Exists(old.Directory))InstallFiles.DirectorySafe(old.Directory);
        store.Record(item);
        // The atomic inventory write is the commit point. Recovery before it
        // puts back the same directory, even when it contains a later edit.
        if(Directory.Exists(old.Directory))Directory.Move(old.Directory,retired);
        index.Versions.RemoveAll(r=>r.Key==key);
        if(index.Active.GetValueOrDefault(old.Id)==key)index.Active.Remove(old.Id);
        store.Save(index);
        if(Directory.Exists(retired) && old.TreeHash!=await InstallFiles.Fingerprint(retired,CancellationToken.None))
            throw new InvalidOperationException("The removed package changed during the operation. COG preserved it for recovery.");
        InstallFiles.DeleteOwned(Path.GetDirectoryName(retired)!,retired);
        Finish(item,InstallStage.Completed,"Receipt SHA-256",0,"Reinstall the published version to recover.",true);
    }
}
