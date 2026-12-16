using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Cog;

public partial class InstallationCenter : UserControl
{
    readonly PackageTransport transport=new();
    readonly InstallStore store=new();
    readonly Dictionary<ToolId,CheckBox> choices=[];
    readonly Dictionary<ToolId,PackageRelease> latest=[];
    SetupSnapshot? snapshot;
    InstallPlan? plan;
    InstallIndex index=new();
    InstallHistory[] history=[];
    CancellationTokenSource? active;
    bool wizard,expert;
    MainWindow Host=>(MainWindow)Window.GetWindow(this);
    public bool Busy=>active!=null;
    public async Task GoalUpdates(ToolId[] ids)
    {
        if(Busy){Say("Finish the current operation before checking for updates.");return;}
        foreach(var entry in choices)entry.Value.IsChecked=ids.Contains(entry.Key);
        CustomPanel.Visibility=Visibility.Visible;
        await CheckUpdates(false);
        UpdatesText.BringIntoView();
    }
    public void Stop()=>active?.Cancel();
    ToolId Selected=>VersionTool.SelectedItem is Choice item?item.Id:ToolId.Codex;
    ToolId[] Selection=>choices.Where(p=>p.Value.IsChecked==true).Select(p=>p.Key).ToArray();
    record Choice(ToolId Id,string Name);
    record Row(ToolId Id,string Name,string Version,string Owner,string Status,Brush Brush);
    public InstallationCenter()
    {
        InitializeComponent();
        var products=Enum.GetValues<ToolId>();
        foreach(var id in products)
        {
            var check=new CheckBox{Content=id.Label(),IsChecked=Tools.Essentials.Contains(id),Width=208,Margin=new Thickness(0,6,6,6)};
            choices[id]=check;Components.Items.Add(check);
        }
        VersionTool.ItemsSource=products.Select(id=>new Choice(id,id.Label())).ToArray();
        VersionTool.SelectedIndex=0;
    }
    public void Mode(bool expertMode)
    {
        expert=expertMode;
        CustomPanel.Visibility=expertMode?Visibility.Visible:Visibility.Collapsed;
        Render();
    }
    public void Begin(bool first=false)
    {
        wizard=first;
        WelcomeActions.Visibility=first?Visibility.Visible:Visibility.Collapsed;
        if(!Busy)_=Run(async token=>
        {
            await Scan(Tools.Standard,false,token);
            Say(snapshot!.Recovery.Length==0?"Local checks complete. Choose an action.":snapshot.Recovery);
        });
    }
    internal async Task Run(Func<CancellationToken,Task> action)
    {
        if(active!=null){Say("An operation is already in progress. Cancel it or wait for completion.");return;}
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(Host.ClosingToken);
        active=limit;
        StopButton.Visibility=Visibility.Visible;
        Transfer.Visibility=Visibility.Visible;Transfer.IsIndeterminate=true;
        CompleteSetup.IsEnabled=ApproveSetup.IsEnabled=false;
        try{await action(limit.Token);}
        catch(Exception ex)
        {
            Say(SetupMessages.Describe(ex),true);
            if(ex is not OperationCanceledException)CustomPanel.Visibility=Visibility.Visible;
        }
        finally
        {
            active=null;StopButton.Visibility=Transfer.Visibility=Visibility.Collapsed;
            Transfer.IsIndeterminate=false;CompleteSetup.IsEnabled=true;ApproveSetup.IsEnabled=plan?.Allowed==true;
        }
    }
    void Say(string text,bool warning=false)
    {
        Operation.Text=text;
        Operation.SetResourceReference(TextBlock.ForegroundProperty,warning?"Warn":"Ink");
        Host.NoteSetup(text);
    }
    void Progress(InstallProgress data)
    {
        if(active==null)return;
        Say(data.Id.Label()+"  •  "+data.Stage+"  •  "+data.Message,data.Stage is InstallStage.Failed or InstallStage.RecoveryRequired);
        Transfer.IsIndeterminate=data.Total is null or 0;
        TransferText.Visibility=data.Stage==InstallStage.Downloading?Visibility.Visible:Visibility.Collapsed;
        if(data.Total>0)Transfer.Value=100d*data.Bytes/data.Total.Value;
        if(data.Stage==InstallStage.Downloading)
        {
            string suffix=data.Total==null?"":" / "+EngineeringTable.Bytes(data.Total.Value);
            if(data.BytesPerSecond>0)suffix+="  •  "+EngineeringTable.Bytes((long)data.BytesPerSecond)+"/s";
            if(data.Remaining!=null)suffix+="  •  about "+Math.Ceiling(data.Remaining.Value.TotalSeconds)+" s left";
            TransferText.Text=$"{data.Bytes:N0} bytes"+suffix;
        }
        else TransferText.Text="";
    }
    async Task Scan(IEnumerable<ToolId> ids,bool thorough,CancellationToken cancel)
    {
        Say(thorough?"Verifying selected runtimes…":"Checking this computer…");
        var settings=Host.SetupSettings();
        var direct=Host.VerifiedTools();
        var items=ids.Concat(Tools.Standard).Append(ToolId.Cog).Distinct().ToArray();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(thorough?220:70));
        var state=await Task.Run(async ()=>
        {
            var status=await SetupInspection.Read(store,settings,items,thorough,timeout.Token,thorough?null:direct);
            return (status,index:store.Load(),history:store.History());
        },cancel);
        cancel.ThrowIfCancellationRequested();
        snapshot=state.status;index=state.index;history=state.history;
        Render();
    }
    void Render()
    {
        if(snapshot==null)return;
        var machine=snapshot.Machine;
        var rows=snapshot.Tools.Values.OrderBy(r=>r.Id).Select(r=>new Row(r.Id,r.Name,
            r.Version==""?"—":r.Version,r.OwnershipText,r.Status.ToString(),
            (Brush)FindResource(r.Working?"Passed":r.Status is Health.Missing or Health.Untested?"Muted":
                r.Status==Health.Damaged?"Failed":"Warn"))).ToArray();
        Overview.ItemsSource=rows;
        MachineText.Text=(LocalData.PrivateTools?"Private tool selection   •   ":"")+$"{machine.Windows}   •   {machine.Architecture}   •   {EngineeringTable.Bytes(machine.FreeBytes)} free   •   "+
            (machine.Elevated?"Elevated":"Standard access")+"\n"+machine.Network+(machine.Proxy?"   •   Proxy configured":"")+
            "   •   "+Host.AuthenticationLabel+
            (expert?"\nPackage managers   "+(machine.Managers.Length>0?string.Join(", ",machine.Managers):"None found")+
            "\nCodex configuration   "+(machine.Configuration?"present":"not found")+"   •   Universal registry   "+
            (machine.Universal?"readable":"optional / absent")+"   •   Android registry   "+(machine.Android?"readable":"optional / absent")+
            (machine.Warnings.Length>0?"\n"+string.Join("\n",machine.Warnings):""):"");
        bool ready=Tools.Essentials.All(id=>snapshot.Tools.GetValueOrDefault(id)?.Working==true);
        IntroLabel.Text=wizard?"FIRST START":"SETUP & MAINTENANCE";
        IntroTitle.Text=ready?"Your Codex tools are installed":snapshot.Tools.GetValueOrDefault(ToolId.Codex)?.Working==true?
            "Codex is available on this computer":"Set up Codex on this computer";
        IntroSummary.Text=ready?"Verify the installation or choose a project. Signing in is a separate step.":
            "Complete setup includes the official CLI and the editor adapter. Review downloads and disk space before installation.";
        NextActions.Visibility=ready?Visibility.Visible:Visibility.Collapsed;
        RootText.Text="New private versions   "+index.Location+"\nNo system PATH change is required.";
        Notify.IsChecked=index.NotifyUpdates;
        HistoryText.Text=history.Length==0?"No installation history.":string.Join("\n",history.Reverse().Select(h=>
            h+"   "+h.Seconds+" s   "+h.Proof+"\n"+h.Recovery));
        RefreshVersion();
    }
    void RefreshVersion()
    {
        if(VersionTool.SelectedItem==null)return;
        var id=Selected;
        var versions=index.Versions.Where(v=>v.Id==id).OrderBy(v=>v.Key==index.Active.GetValueOrDefault(id)).ThenByDescending(v=>v.VerifiedAt).ToArray();
        PrivateVersions.ItemsSource=versions;
        if(versions.Length>0)PrivateVersions.SelectedIndex=0;
        var latestVersion=latest.GetValueOrDefault(id)?.Version;
        VersionInfo.Text=(index.Pins.TryGetValue(id,out var pin)?"Pinned to "+pin:"Stable release by default")+
            (index.Ignored.TryGetValue(id,out var ignore)?"   •   Ignoring "+ignore:"")+
            (latestVersion==null?"":"   •   Latest "+latestVersion)+
            (index.Selected(id) is {} selected?"\nActive   "+selected.Version+"   •   "+selected.FullName:"")+
            "\nUse an exact version for an older or preview release.";
    }
    void OverviewChanged(object sender,SelectionChangedEventArgs e)
    {
        if(Overview.SelectedItem is not Row row || snapshot?.Tools.GetValueOrDefault(row.Id) is not {} status)return;
        VersionTool.SelectedIndex=(int)status.Id;
        SelectionNote.Text=status.Detail+(expert?"\n"+status.Path+"\n"+status.Source+"   "+string.Join(", ",status.Capabilities??[]):"");
    }
    void VersionChanged(object sender,SelectionChangedEventArgs e){VersionText.Text="";RefreshVersion();}
    void CustomClick(object sender,RoutedEventArgs e)
    {
        CustomPanel.Visibility=Visibility.Visible;
        CustomPanel.Dispatcher.InvokeAsync(()=>CustomPanel.BringIntoView(new Rect(0,0,10,140)));
    }
    void DiscardClick(object sender,RoutedEventArgs e)=>Discard();
    void Discard(){plan=null;PlanPanel.Visibility=Visibility.Collapsed;}
    void StopClick(object sender,RoutedEventArgs e){Stop();Say("Cancelling… External installers finish under Windows control.");}
    void ContinueClick(object sender,RoutedEventArgs e){Host.CompleteWelcome();Host.Visit(0);}
    void SignInClick(object sender,RoutedEventArgs e){Host.CompleteWelcome();Host.Visit(5);}
    void AcpClick(object sender,RoutedEventArgs e)=>Host.Visit(15);
    void DevelopmentClick(object sender,RoutedEventArgs e)=>Host.Visit(6);
    void HelpClick(object sender,RoutedEventArgs e)=>Help.Visibility=Help.IsVisible?Visibility.Collapsed:Visibility.Visible;
    async void UseExistingClick(object sender,RoutedEventArgs e)
    {
        await Host.RefreshLocal();
        ContinueClick(sender,e);
    }
    async void VerifyClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        Discard();
        await Scan(Selection,true,token);
        var issues=snapshot!.Tools.Values.Where(t=>Selection.Contains(t.Id)&&!t.Working).ToArray();
        Say(issues.Length==0?"Verification completed. See each component's evidence below.":
            "Needs attention   "+string.Join(", ",issues.Select(r=>r.Name))+". Select Repair to review changes.",issues.Length>0);
    });
    async void CompleteClick(object sender,RoutedEventArgs e)=>await Prepare(new(Tools.Essentials));
    async void CliClick(object sender,RoutedEventArgs e)=>await Prepare(new([ToolId.Codex]));
    async void AdapterClick(object sender,RoutedEventArgs e)=>await Prepare(new([ToolId.Acp]));
    async void RepairClick(object sender,RoutedEventArgs e)=>await Prepare(new(Tools.Essentials,PlanAction.Repair));
    async void SelectedClick(object sender,RoutedEventArgs e)=>await Prepare(Custom(PlanAction.Install));
    async void UpdateSelectedClick(object sender,RoutedEventArgs e)=>await Prepare(Custom(PlanAction.Update));
    async void RepairSelectedClick(object sender,RoutedEventArgs e)=>await Prepare(Custom(PlanAction.Repair));
    async void UpdateAllClick(object sender,RoutedEventArgs e)=>await Prepare(new(index.Active.Keys.ToArray(),PlanAction.Update,ManagedOnly:true));
    async void ExactClick(object sender,RoutedEventArgs e)=>await Prepare(Custom(PlanAction.Install,true));
    InstallRequest Custom(PlanAction action,bool exact=false)
    {
        var ids=exact?[Selected]:Selection;
        var versions=ids.Contains(Selected) && VersionText.Text.Trim().Length!=0?new Dictionary<ToolId,string>{{Selected,VersionText.Text.Trim()}}:null;
        return new(ids,action,versions,AllowPreview.IsChecked==true,(SourceKind)Channel.SelectedIndex);
    }
    public Task Prepare(InstallRequest request)=>Run(async token=>
    {
        Discard();Host.TopOfPage();
        if(request.Selection.Length==0){Say("Select the components you want to manage.");CustomClick(this,new());return;}
        var dependencies=InstallPlanner.Order(request.Selection,id=>InstallPlanner.Dependencies(id,request.Source));
        await Scan(dependencies,request.Action==PlanAction.Repair,token);
        Say("Checking publisher metadata and resolving dependencies…");
        var current=snapshot!.Tools;
        var result=await Task.Run(()=>new InstallPlanner(new ReleaseCatalog(transport)).Plan(request,index,current,token),token);
        token.ThrowIfCancellationRequested();
        if(result.Changes.Length==0 && result.Allowed)
        {
            Say("No changes needed. "+string.Join("  ",result.Entries.Select(e=>e.Id.Label()+"   "+e.Decision)));
            if(request.Action==PlanAction.Install)Host.CompleteWelcome();
            return;
        }
        var text=new StringBuilder();
        foreach(var step in result.Entries)
        {
            text.AppendLine($"{step.Id.Label()}   •   {step.Role}   •   {step.Current.Status} {step.Current.Version}   {step.Current.Owner.Label()}");
            if(step.Release is {} r)
            {
                text.AppendLine($"  → {r.Version}   •   {r.Source}   •   {r.PackageId}");
                if(step.Dependencies.Length>0)text.AppendLine("  Requires   "+string.Join(", ",step.Dependencies.Select(d=>d.Label())));
                text.AppendLine("  "+string.Join("  •  ",r.Files.Select(f=>f.Proof).Distinct()));
            }
            text.AppendLine("  "+step.Decision).AppendLine();
        }
        text.Append("Private versions go to "+result.RuntimeRoot+". COG will use the verified version. No global PATH edit. External installers control their own changes.");
        PlanText.Text=text.ToString();
        Say("Checking saved packages and storage requirements…");
        var budget=await Task.Run(()=>InstallBudget.Measure(result,store.Cache,token),token);
        PlanTotals.Text=(budget.SizesKnown?"Download   ":"Known download   ")+EngineeringTable.Bytes(budget.DownloadBytes)+
            "   •   Estimated workspace   "+EngineeringTable.Bytes(budget.AdditionalBytes)+
            (budget.SavedBytes>0?"\nAlready downloaded and verified   "+EngineeringTable.Bytes(budget.SavedBytes):"")+
            (budget.SizesKnown?"":"\nSome package sizes are unavailable. External dependencies may require more space.");
        plan=result;PlanPanel.Visibility=Visibility.Visible;
        Say(result.Allowed?"Review the plan, then approve once to start.":"A dependency needs attention. Adjust your selection and retry.",!result.Allowed);
        PlanPanel.BringIntoView();
    });
    async void ApproveClick(object sender,RoutedEventArgs e)
    {
        if(Busy || plan is not {Allowed:true} accepted)return;
        if(Host.DevelopmentBusy){Say("Wait for the development checks to finish or cancel them before installing.",true);return;}
        bool completed=false;
        await Run(async token=>
        {
            Discard();Host.TopOfPage();
            var progress=new Progress<InstallProgress>(Progress);
            var outcome=await Task.Run(()=>new InstallEngine(store,transport).Execute(accepted,progress,token),token);
            if(outcome.Completed>0)
            {
                Host.CompleteWelcome();
                await Host.InstallationChanged(accepted.Changes.Take(outcome.Completed).Select(s=>s.Id));
            }
            await Scan(accepted.Entries.Select(s=>s.Id),false,Host.ClosingToken);
            if(outcome.Status==InstallStage.PartiallyCompleted && outcome.SetupPath is {} setup)
            {
                var update=accepted.Changes.Single(s=>s.Id==ToolId.Cog).Release!;
                Say("COG "+update.Version+" is ready. The current version remains active until you finish setup.");
                await Host.HandoffSetup(setup,update);
                return;
            }
            completed=outcome.Status==InstallStage.Completed;
            Say(outcome.Message,!completed);
        });
        Host.FinishedSetup(completed);
    }
}
