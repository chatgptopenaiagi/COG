using System.IO;

namespace Cog;

public partial class MainWindow
{
    internal bool SetupBusy=>SetupPane.Busy;
    internal bool DevelopmentBusy=>DevelopmentPane.Busy;
    internal CapabilitySet? DevelopmentCapabilities=>caps;
    internal string DevelopmentFolder {get=>ProjectPath;set=>WorkingPath.Text=value;}
    internal void OpenToolFolder(string path)=>_=OpenFolder(path);
    internal void ShowRecovery(){Expert.IsChecked=true;Visit(9);}
    internal void DevelopmentCodex()=>_=Launch(SessionAction.New);
    internal void FinishedSetup(bool completed){if(!closing)DevelopmentPane.AfterInstallation(completed);}
    internal async void DevelopmentUpdates(ToolId[] ids)
    {
        requestingPlan=true;
        try{Visit(14);}
        finally{requestingPlan=false;}
        await SetupPane.GoalUpdates(ids);
    }

    ScopedEnvironment? developmentScope;
    DevelopmentLaunch? boundLaunch;
    CapabilitySet? LauncherCapabilities=>boundLaunch?.Capabilities??caps;
    Installation? LauncherCli=>boundLaunch?.Installation??cli;
    string LauncherShell=>developmentScope?.Tools.FirstOrDefault(t=>t.Id=="powershell")?.Path??shell?.Path??"";
    string SelectedLauncherPath=>LauncherCli?.Path??settings.CodexPath;
    ActivationChoice? scopeOptions;
    string scopeFailure="";
    CancellationTokenSource? loadingScope;
    Task? pendingScope;
    bool sessionScope;
    HostMode? priorHost;
    bool? priorNoAlt;

    internal Task<DevelopmentLaunch?> BindDevelopmentScope(ScopedEnvironment scope,CancellationToken cancel)
    {
        var snapshot=settings.Snapshot();
        return Task.Run(()=>DevelopmentLaunch.Bind(scope,snapshot,capabilityEngine,cancel),cancel).WaitAsync(cancel);
    }
    internal void SetDevelopmentScope(ScopedEnvironment scope,ActivationChoice choice,DevelopmentLaunch? binding,string project,bool session=true)
    {
        ClearDevelopmentScope();
        developmentScope=scope;
        boundLaunch=binding;
        scopeOptions=choice;
        sessionScope=session && project.Length==0;
        if(binding!=null){ClearInventory();ApplyCapabilities(true);RenderState();}
        else SetHosts();
        ApplyScopeOptions();
        DevelopmentPane.ShowActivation(scope.Summary);
        SchedulePreview();
    }
    void ApplyScopeOptions()
    {
        if(scopeOptions==null)return;
        if(scopeOptions.Terminal is {} host && HostChoice.Items.Contains(host.ToString()) && priorHost==null)
        {
            priorHost=SelectedHost;
            HostChoice.SelectedItem=host.ToString();
        }
        if(scopeOptions.NoAltScreen && NoAlternate.IsEnabled && priorNoAlt==null)
        {
            priorNoAlt=NoAlternate.IsChecked==true;
            NoAlternate.IsChecked=true;
        }
    }
    internal void ClearDevelopmentScope()
    {
        loadingScope?.Cancel();
        loadingScope=null;pendingScope=null;
        if(priorHost!=null && SelectedHost==scopeOptions?.Terminal && HostChoice.Items.Contains(priorHost.ToString()))
            HostChoice.SelectedItem=priorHost.ToString();
        if(priorNoAlt!=null && NoAlternate.IsChecked==true)NoAlternate.IsChecked=priorNoAlt==true && NoAlternate.IsEnabled;
        priorHost=null;priorNoAlt=null;
        bool restore=boundLaunch!=null,resetShell=developmentScope!=null;
        sessionScope=false;scopeFailure="";scopeOptions=null;developmentScope=null;boundLaunch=null;
        if(restore && !closing){ClearInventory();ApplyCapabilities(true);RenderState();}
        else if(resetShell && !closing)SetHosts();
        if(!closing)DevelopmentPane.ShowActivation("No development selection applied in this window.");
        SchedulePreview();
    }
    void ReloadDevelopmentScope()
    {
        if(closing || sessionScope)return;
        ClearDevelopmentScope();
        string project=ProjectPath;
        if(!Path.IsPathFullyQualified(project))return;
        loadingScope=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        pendingScope=FindSavedScope(project,loadingScope);
    }
    async Task FindSavedScope(string project,CancellationTokenSource request)
    {
        using(request)
        {
            request.CancelAfter(TimeSpan.FromSeconds(50));
            var token=request.Token;
            try
            {
                await Task.Delay(320,token);
                var (choice,scope)=await Task.Run(async ()=>
                {
                    var records=new DevelopmentRegistry(LocalData.Root).Load();
                    var saved=DevelopmentResolver.Saved(records,project);
                    return (saved,saved==null?null:await new ToolActivation(records).Resolve(saved,token));
                },token).WaitAsync(token);
                if(loadingScope!=request || closing || project!=ProjectPath)return;
                var binding=scope==null?null:await BindDevelopmentScope(scope,token);
                if(loadingScope!=request || closing || project!=ProjectPath)return;
                loadingScope=null;pendingScope=null;
                if(choice!=null && scope!=null)SetDevelopmentScope(scope,choice,binding,project,false);
            }
            catch
            {
                if(loadingScope==request && !closing)
                    scopeFailure="A saved development selection could not be verified. Review Development or use a standard launch.";
            }
            finally
            {
                if(request==loadingScope){loadingScope=null;pendingScope=null;}
                SchedulePreview();
            }
        }
    }
    string ScopeMessage()=>scopeFailure!=""?scopeFailure:loadingScope!=null?"Looking up saved development settings…":
        developmentScope!=null?$"{developmentScope.Tools.Count} tools selected for new processes. "+
            (boundLaunch==null?"Review them in Development.":"Launching Codex "+boundLaunch.Installation.Version+" for this selection."):
        "Your terminal stays open when you close COG.";
    async Task<bool> ConfirmScope()
    {
        if(pendingScope!=null)await Task.WhenAny(pendingScope,Task.Delay(900));
        if(closing)return false;
        if(scopeFailure=="" && loadingScope==null)return true;
        if(!Confirm(ScopeMessage()+"\n\nContinue without the extra tools? This leaves your saved choices intact."))return false;
        ClearDevelopmentScope();
        return true;
    }
    async Task<bool> RevalidateScope(ScopedEnvironment expected)
    {
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            await Task.Run(()=>expected.Recheck(timeout.Token),timeout.Token).WaitAsync(timeout.Token);
            return !closing && ReferenceEquals(expected,developmentScope);
        }
        catch
        {
            ClearDevelopmentScope();
            scopeFailure="Selected development tools changed or could not be checked. Discover them again or use a standard launch.";
            if(!closing)Error(scopeFailure);
            return false;
        }
    }
    async Task<bool> VerifyLauncher()
    {
        if(!await ConfirmScope())return false;
        var scope=developmentScope;
        var binding=boundLaunch;
        if(scope==null || binding==null)return await VerifyForAction() && ReferenceEquals(scope,developmentScope);
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(26));
            var snapshot=settings.Snapshot();
            if(await Task.Run(()=>binding.IsCurrent(scope,snapshot,timeout.Token),timeout.Token).WaitAsync(timeout.Token))
                return !closing && ReferenceEquals(boundLaunch,binding) && ReferenceEquals(scope,developmentScope);
        }
        catch(OperationCanceledException) when(closing){return false;}
        catch{}
        if(ReferenceEquals(scope,developmentScope))
        {
            ClearDevelopmentScope();
            scopeFailure="The selected CLI or a dependency changed. Refresh Development and activate again, or continue with the standard CLI.";
            if(!closing)Error(scopeFailure);
        }
        return false;
    }
}
