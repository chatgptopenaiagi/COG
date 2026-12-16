using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Cog;

public partial class DevelopmentCenter:UserControl
{
    readonly DevelopmentRegistry registry=new(LocalData.Root);
    readonly DevelopmentDiscovery discovery=new(LocalData.Root);
    readonly InfrastructureGuidance guidance=new(LocalData.Root);
    MainWindow Host=>(MainWindow)Window.GetWindow(this);
    DevelopmentState state=new();
    ProjectReadiness? project;
    HardwareReport? hardware;
    CancellationTokenSource? active;
    bool expert,initialized,loaded,updating;
    public bool Busy=>active!=null;
    public void Stop()=>active?.Cancel();
    static Visibility Show(bool yes)=>yes?Visibility.Visible:Visibility.Collapsed;
    Brush ColorOf(string key)=>(Brush)FindResource(key);
    record ItemRow(DevelopmentTool Item,Brush Color)
    {
        public string Sub=>Item.Id is "codex" or "codex-acp"?
            Path.GetFileName(Item.Path)+"  •  "+(Item.Variant!=""?Item.Variant:Item.Owner.Label()):
            Item.Variant!=""?Item.Variant:Item.Owner.Label();
        public override string ToString()=>Item.Name+"  "+Item.Version+"  "+Item.StateLabel+"  "+Item.Path;
    }
    record CopyRow(string Name,string Path);
    DevelopmentTool[] Picked=>Records.SelectedItems.Cast<ItemRow>().Select(r=>r.Item).ToArray();
    EnvironmentRecipe Current=>(EnvironmentRecipe?)Goal.SelectedItem??EnvironmentRecipe.BuiltIns[0];
    EnvironmentRecipe SelectedRecipe=>(EnvironmentRecipe?)RecipeList.SelectedItem??Current;
    public DevelopmentCenter()
    {
        InitializeComponent();
        ScanDepth.ItemsSource=Enumerable.Range(1,12).Select(n=>"Depth "+n).ToArray();
        ScanDepth.SelectedIndex=3;
        StateFilter.ItemsSource=new[]{"All states","Passed a test","Has workload","Ready to probe","Needs review","Shadowed","Not on PATH",
            "COG managed","Project managed","Package manager","System managed","User managed","Missing","Incomplete","Incompatible","Failed"};
        StateFilter.SelectedIndex=0;
        RecipeTerminal.ItemsSource=new[]{"Launcher choice"}.Concat(Enum.GetNames<HostMode>()).ToArray();
        RecipeTool.ItemsSource=DevelopmentCatalog.Items.Values.OrderBy(d=>d.Name).Select(t=>t.Id+"    •    "+t.Name).ToArray();
        RecipeTool.SelectedIndex=0;
        RegistryLocation.Text="COG inventory    "+registry.Inventory+"\nThe optional Codex registries remain read-only. Location exports are private files.";
        Goal.ItemsSource=RecipeList.ItemsSource=EnvironmentRecipe.BuiltIns;
        Goal.SelectedIndex=RecipeList.SelectedIndex=0;
        initialized=true;
        OverviewTab.IsChecked=true;
    }
    public void Mode(bool value)
    {
        expert=value;
        SelectionExpert.Visibility=Show(expert);
        if(loaded && initialized)Render();
    }
    public void ThemeChanged(){if(initialized)Render();}
    public void ProjectChanged(string folder)
    {
        if(project!=null && !string.Equals(project.Root,folder,StringComparison.OrdinalIgnoreCase))
        {
            project=null;ProjectText.Text="The project changed. Analyze this folder before using its requirements.";ProjectOnly.IsChecked=false;
        }
        ProjectLocation.Text=folder;
        InvalidateGuidance();
    }
    public void InvalidateScan()=>loaded=false;
    public void Begin()
    {
        ProjectChanged(Host.DevelopmentFolder);
        if(loaded || Busy){Render();return;}
        _=Run(async token=>
        {
            state=await Task.Run(registry.Load,token);
            loaded=true;Render();
            if(state.Instruments.Count==0 && !Host.SetupBusy)await Discover(ScanMode.Standard,"",token);
            else Say("Saved evidence loaded. Discover tools to check for changes.");
        });
    }
    async Task Run(Func<CancellationToken,Task> operation)
    {
        if(Busy){Say("A development check is running. Cancel it or wait for the results.",true);return;}
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(Host.ClosingToken);
        active=limit;StopScan.Visibility=ScanProgress.Visibility=Visibility.Visible;ScanProgress.IsIndeterminate=true;
        ReviewAccept.IsEnabled=RunDiscovery.IsEnabled=Prepare.IsEnabled=RunWorkloads.IsEnabled=false;
        try{await operation(limit.Token);}
        catch(OperationCanceledException){Say("Cancelled. Completed checks are retained. You can retry the operation.",true);}
        catch(Exception e)
        {
            Say(SetupMessages.Describe(e),true);
            try{state=await Task.Run(registry.Load);Render();}catch{Say("The protected tool inventory is unreadable. Review a backup under Reports & recovery.",true);}
        }
        finally
        {
            active=null;StopScan.Visibility=ScanProgress.Visibility=Visibility.Collapsed;ScanProgress.IsIndeterminate=false;
            ReviewAccept.IsEnabled=RunDiscovery.IsEnabled=Prepare.IsEnabled=RunWorkloads.IsEnabled=true;
        }
    }
    void Say(string message,bool attention=false)
    {
        ScanStatus.Text=message;
        ScanStatus.SetResourceReference(TextBlock.ForegroundProperty,attention?"Warn":Busy?"Blue":"Muted");
        if(Window.GetWindow(this) is MainWindow host && IsVisible)host.NoteSetup(message);
    }
    public void ShowTab(int number)
    {
        ((RadioButton)Sections.Children[number]).IsChecked=true;
        if(Window.GetWindow(this) is MainWindow host)host.TopOfPage();
    }
    void SectionChanged(object sender,RoutedEventArgs e)
    {
        if(!initialized)return;
        int n=int.Parse((string)((RadioButton)sender).Tag);
        for(int i=0;i<Panels.Children.Count;i++)Panels.Children[i].Visibility=Show(i==n);
        if(n==4)RenderLab();
        if(n==5)RefreshGuidance();
        if(n==6)RefreshCopies();
    }
    void SectionClick(object sender,RoutedEventArgs e)=>ShowTab(int.Parse((string)((Button)sender).Tag));
    void StopClick(object sender,RoutedEventArgs e)=>Stop();
    void SetupClick(object sender,RoutedEventArgs e)=>Host.Visit(14);
    void RecoveryClick(object sender,RoutedEventArgs e)=>Host.ShowRecovery();
    void OpenCodexClick(object sender,RoutedEventArgs e)=>Host.DevelopmentCodex();
    void ScanKindChanged(object sender,SelectionChangedEventArgs e)
    {
        if(ScanDepth!=null)ScanDepth.Visibility=Show(ScanKind.SelectedIndex>=2);
    }
    async void ScanClick(object sender,RoutedEventArgs e)
    {
        var mode=sender==RunDiscovery?(ScanMode)ScanKind.SelectedIndex:ScanMode.Standard;
        string folder="";
        if(mode==ScanMode.Custom)
        {
            var dialog=new OpenFolderDialog{Title="Choose a local tool folder"};
            if(dialog.ShowDialog(Host)!=true)return;
            folder=dialog.FolderName;
        }
        await Run(token=>Discover(mode,folder,token));
    }
    async Task Discover(ScanMode mode,string folder,CancellationToken cancel)
    {
        if(Host.SetupBusy)throw new InvalidOperationException("Installation Center is working. Retry the scan when it finishes.");
        Dismiss();
        using var bound=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        bound.CancelAfter(TimeSpan.FromMinutes(mode is ScanMode.Advanced or ScanMode.Custom?6:2));
        var settings=Host.SetupSettings();
        var request=new ScanRequest(mode,settings.CodexHome,Host.DevelopmentFolder,folder,ScanDepth.SelectedIndex+1,
            Host.DevelopmentCapabilities?.Path??"");
        var source=active;
        var progress=new Progress<ScanProgress>(p=>
        {
            if(source==active && !bound.IsCancellationRequested)
                Say($"{p.Phase}   •   {p.Locations} locations   •   {p.Instruments} records");
        });
        var result=await discovery.Discover(request,progress,bound.Token).WaitAsync(bound.Token);
        cancel.ThrowIfCancellationRequested();
        state=await Task.Run(()=>discovery.Commit(result),cancel);
        loaded=true;Render();
        Say($"{state.Instruments.Count} records   •   {result.Visited} locations   •   {result.Duration.TotalSeconds:F1} s"+
            (result.Notes.Length==0?"":"\n"+string.Join("  ",result.Notes.Take(3))),result.Notes.Length!=0);
    }
    void Render()
    {
        if(!initialized || updating)return;
        updating=true;
        try
        {
            string? category=CategoryFilter.SelectedItem as string;
            CategoryFilter.ItemsSource=new[]{"All categories"}.Concat(state.Instruments.Select(t=>t.Category).Distinct().Order()).ToArray();
            CategoryFilter.SelectedIndex=Math.Max(0,CategoryFilter.Items.IndexOf(category));
            var selected=SelectedRecipe.Id;var goal=Current.Id;
            var options=EnvironmentRecipe.BuiltIns.Concat(state.Profiles).ToArray();
            Goal.ItemsSource=RecipeList.ItemsSource=options;
            Goal.SelectedItem=options.FirstOrDefault(e=>e.Id==goal)??options[0];
            RecipeList.SelectedItem=options.FirstOrDefault(e=>e.Id==selected)??Current;
            var all=state.Instruments;
            RegisteredCount.Text=all.Count.ToString("N0");CategoryCount.Text=all.Select(t=>t.Category).Distinct().Count().ToString();
            VerifiedCount.Text=all.Count(t=>t.Condition==ToolCondition.Verified).ToString();
            AttentionCount.Text=all.Count(t=>!t.Available || t.Condition==ToolCondition.VerificationFailed).ToString();
            UpdateCount.Text=all.Any(t=>t.Update!="")?all.Count(t=>t.Update!="").ToString():"—";
            SnapshotHint.Text=$"{all.Count(t=>t.Condition==ToolCondition.Incomplete)} incomplete   •   {all.Count(t=>t.Shadowed)} shadowed   •   "+
                $"{state.Profiles.Count} custom profiles   •   {state.Projects.Count} project selections"+
                (state.Saved==default?"":$"\nInventory saved {state.Saved.ToLocalTime():g}. Update availability requires an online check.");
            if(hardware!=null)HardwareText.Text=hardware.Summary(state);
            GoalReadinessRows.ItemsSource=options.Select(goal=>
            {
                var status=GoalReadiness.Measure(DevelopmentResolver.Resolve(state,goal.Requires));
                return new {Goal=goal,Status=status,Color=ColorOf(status.Failed>0?"Failed":status.Unresolved>0?"Warn":
                    status.Complete?"Passed":status.Tested>0?"Blue":"Muted")};
            }).ToArray();
            RegistryHistory.Text=string.Join("\n",state.History.AsEnumerable().Reverse().Take(60));
            if(project!=null)ProjectText.Text=project.Summary(state);
            RenderGoal();RenderRecipe();Filter();RenderLab();RefreshGuidance();
            if(ReportsTab.IsChecked==true)RefreshCopies();
        }
        finally{updating=false;}
    }
    void RenderGoal()
    {
        var results=DevelopmentResolver.Resolve(state,Current.Requires);
        var status=GoalReadiness.Measure(results);
        int missing=status.Unresolved;
        GoalSummary.Text=status.Failed>0?status.Label:missing>0?$"{missing} required tool{(missing==1?"":"s")} to resolve":
            status.Complete?"All required checks passed":status.Required==0?"No required tools":"Required tools located";
        if(!loaded)GoalSummary.Text="Ready to discover tools";
        NeedsList.ItemsSource=results.Select(r=>new{Name=r.Requirement.Display,
            Value=r.Satisfied?r.Tool!.StateLabel+(r.Tool.Version!=""?"   "+r.Tool.Version:""):r.Condition.ToString(),
            Color=ColorOf(r.Satisfied?ConditionColor(r.Tool!):r.Requirement.Optional?"Muted":"Warn")}).ToArray();
    }
    void ChooseGoalClick(object sender,RoutedEventArgs e)
    {
        if(sender is Button {Tag:EnvironmentRecipe recipe})
        {
            Goal.SelectedItem=recipe;
            Host.TopOfPage();
            Goal.Focus();
        }
    }
    static string ConditionColor(DevelopmentTool tool)=>tool.Condition switch
    {
        ToolCondition.Verified=>"Passed",
        ToolCondition.VerificationFailed or ToolCondition.Damaged or ToolCondition.RecoveryRequired=>"Failed",
        ToolCondition.ExternalLimitation or ToolCondition.Incomplete or ToolCondition.Incompatible or ToolCondition.Outdated or
            ToolCondition.PartiallyVerified=>"Warn",
        ToolCondition.Available=>tool.ActiveAllowed?"Blue":"Muted",
        _=>"Muted"
    };
    void GoalChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!initialized || updating)return;
        RecipeList.SelectedItem=Current;
        RenderGoal();RenderLab();InvalidateGuidance();Dismiss();
    }
    void FilterChanged(object sender,RoutedEventArgs e){if(initialized && !updating)Filter();}
    static bool MatchState(DevelopmentTool t,int filter)=>filter switch
    {
        1=>t.Condition==ToolCondition.Verified,2=>t.Definition.Test!=Workload.None,3=>t.ActiveAllowed && t.Definition.CanProbe,
        4=>!t.Available || t.Condition is ToolCondition.VerificationFailed or ToolCondition.ExternalLimitation || t.Shadowed,
        5=>t.Shadowed,6=>!t.OnPath,7=>t.Owner==Ownership.CogManaged,8=>t.Owner==Ownership.Project,9=>t.Owner==Ownership.PackageManager,
        10=>t.Owner==Ownership.SystemManaged,11=>t.Owner==Ownership.UserManaged,12=>t.Condition==ToolCondition.Missing,
        13=>t.Condition==ToolCondition.Incomplete,14=>t.Condition==ToolCondition.Incompatible,15=>t.Condition==ToolCondition.VerificationFailed,
        _=>true
    };
    void Filter()
    {
        string[] words=SearchTools.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        string[] previous=Picked.Select(t=>t.Key).ToArray();
        var rows=state.Instruments.Where(t=>
            (CategoryFilter.SelectedIndex<=0 || t.Category==CategoryFilter.SelectedItem?.ToString()) &&
            MatchState(t,StateFilter.SelectedIndex) && (ProjectOnly.IsChecked!=true || project?.Requirements.Any(n=>n.Id==t.Id)==true) &&
            (UpdatesOnly.IsChecked!=true || t.Update!="") && words.All(word=>
                $"{t.Name} {t.Id} {t.Path} {t.Vendor} {t.Category} {t.Variant} {t.Version} {t.Architecture} {t.StateLabel} {t.Owner.Label()} {t.Source}"
                .Contains(word,StringComparison.OrdinalIgnoreCase)))
            .Select(t=>new ItemRow(t,ColorOf(ConditionColor(t)))).ToArray();
        Records.ItemsSource=rows;
        foreach(var row in rows.Where(row=>previous.Contains(row.Item.Key)))Records.SelectedItems.Add(row);
        if(Records.SelectedIndex<0 && rows.Length!=0)Records.SelectedIndex=0;
        CountResults.Text=$"{rows.Length} records shown   •   Ctrl or Shift selects multiple versions";
        if(ProjectOnly.IsChecked==true && project==null)CountResults.Text="Analyze the project first.";
        RenderRecord();
    }
    void RecordChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!initialized || updating)return;RenderRecord();InvalidateGuidance();RenderLab();
    }
    void RenderRecord()
    {
        var selected=Picked;
        var t=selected.FirstOrDefault();
        Details.Text=t==null?"Select a record.":selected.Length>1?string.Join("\n",selected.Select(r=>r.Name+"   "+r.Version+"    "+r.Path)):
            expert?DevelopmentReports.Describe(t):$"{t.Name}    {t.Version}\n{DevelopmentReports.Explain(t).What} {DevelopmentReports.Explain(t).Recommendation}\n{t.Path}";
        Identify.IsEnabled=selected.Any(r=>r.Available && (r.Definition.CanProbe || r.Definition.Test!=Workload.None));
        SelectTools.IsEnabled=selected.Any(ToolActivation.ShouldSelect);
        ItemFolder.IsEnabled=t!=null;
        FixRecord.IsEnabled=selected.Any(r=>r.Definition.Product!=null || DevelopmentRepair.Package(r.Id,r.Version,r.Package)!="");
        UpdateRecord.IsEnabled=selected.Any(r=>r.Preferred && r.Owner==Ownership.CogManaged && r.Definition.Product!=null);
    }

    void InspectClick(object sender,RoutedEventArgs e)
    {
        if(Picked.FirstOrDefault() is not {} item)return;
        switch((string)((Button)sender).Tag)
        {
            case "needs":
                var dependencies=DevelopmentResolver.Resolve(state,item.Dependencies.Select(id=>new ToolRequirement(id)));
                Details.Text=dependencies.Length==0?"No additional tool dependency recorded.":string.Join("\n",dependencies.Select(r=>r.Label));
                break;
            case "docs":Host.Link(item.Definition.Docs);break;
            case "history":Details.Text=DevelopmentReports.History(state.Evidence.Where(r=>r.ToolKey==item.Key));break;
            default:Details.Text=DevelopmentReports.Describe(item);break;
        }
    }
    void FolderClick(object sender,RoutedEventArgs e)
    {
        if(Picked.FirstOrDefault() is {} item)Host.OpenToolFolder(Path.GetDirectoryName(item.Path)??item.Root);
    }
    async void HardwareClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        Say("Checking hardware and driver status…");
        hardware=await Task.Run(()=>HardwareOverview.Read(state,LocalData.Root,token),token);
        HardwareText.Text=hardware.Summary(state);
        Say("Hardware check finished. Compilation results are recorded separately.");
    });
    void CheckUpdatesClick(object sender,RoutedEventArgs e)=>Host.DevelopmentUpdates(Current.Requires
        .Select(r=>DevelopmentCatalog.Get(r.Id).Product).OfType<ToolId>().Distinct().ToArray());
    async void AnalyzeClick(object sender,RoutedEventArgs e)=>await Run(Analyze);
    async Task Analyze(CancellationToken token)
    {
        string folder=Host.DevelopmentFolder;
        var report=await Task.Run(()=>ProjectAnalyzer.Analyze(folder,token),token);
        await Discover(ScanMode.Standard,"",token);
        if(Host.DevelopmentFolder!=folder)throw new InvalidOperationException("The selected folder changed. Analyze it again.");
        project=report;ProjectText.Text=report.Summary(state);ProjectLocation.Text=folder;
        Filter();RenderLab();
        Say($"Reviewed {report.Markers.Length} project {(report.Markers.Length==1?"file":"files")}. No project scripts were run.");
    }
    async void ProjectClick(object sender,RoutedEventArgs e)
    {
        bool create=(string?)((Button)sender).Tag=="New";
        var dialog=new OpenFolderDialog{Title=create?"Create a folder with New folder, then select it":"Choose an existing project"};
        if(dialog.ShowDialog(Host)!=true)return;
        Host.DevelopmentFolder=dialog.FolderName;
        ShowTab(2);await Run(Analyze);
    }
    void ProjectToolsClick(object sender,RoutedEventArgs e)
    {
        if(project==null){Say("Analyze the selected project first.",true);return;}
        CategoryFilter.SelectedIndex=0;StateFilter.SelectedIndex=0;SearchTools.Clear();UpdatesOnly.IsChecked=false;
        ProjectOnly.IsChecked=true;Filter();ShowTab(1);
    }
    async void ProjectCodexClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        if(project==null)await Analyze(token);
        if(project!.Requirements.Length==0){Say("No specific tool requirements found. Opening the normal Codex launcher.");Host.Visit(1);return;}
        var results=project.Resolve(state);
        if(results.Any(r=>!r.Satisfied && !r.Requirement.Optional)){Offer(results,PlanAction.Install,project.SdkRoot);return;}
        await Activate(DevelopmentResolver.Choose(results),"codex",token);
    });
    async void ProjectPlanClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        if(project==null)await Analyze(token);
        Offer(project!.Resolve(state),PlanAction.Install,project.SdkRoot);
    });
    async void PrepareClick(object sender,RoutedEventArgs e)=>await PrepareGoal(PlanAction.Install);
    async void RepairGoalClick(object sender,RoutedEventArgs e)=>await PrepareGoal(PlanAction.Repair);
    async void AiClick(object sender,RoutedEventArgs e)
    {
        Goal.SelectedItem=EnvironmentRecipe.BuiltIns.First(p=>p.Id=="ai");
        await PrepareGoal(PlanAction.Install);
    }
    async Task PrepareGoal(PlanAction action)=>await Run(async token=>
    {
        await Discover(ScanMode.Standard,"",token);
        var results=DevelopmentResolver.Resolve(state,Current.Requires);
        Offer(results,action);
    });
    static Resolution RecordResolution(DevelopmentTool tool)=>
        new(new(tool.Id),tool,tool.Condition,DevelopmentReports.Explain(tool).Recommendation);
    void RepairRecordClick(object sender,RoutedEventArgs e)=>ReviewSelected(PlanAction.Repair);
    void UpdateRecordClick(object sender,RoutedEventArgs e)=>ReviewSelected(PlanAction.Update);
    void ReviewSelected(PlanAction action)
    {
        try{Offer(Picked.Select(RecordResolution),action);}
        catch(Exception ex){Say(SetupMessages.Describe(ex),true);}
    }
    DevelopmentPlan? actionPlan;
    ToolRequirement[] plannedRequirements=[];
    string plannedSdk="";
    Func<CancellationToken,Task>? review;
    void Offer(IEnumerable<Resolution> requests,PlanAction action,string sdk="",AndroidCatalog? catalog=null)
    {
        var items=requests.ToArray();
        var plan=DevelopmentRepair.Plan(state,items,action,sdk,catalog);
        if(plan.AndroidLookup!="")
        {
            Review("Find Android SDK packages",plan.Summary(state),"Check Google packages",async token=>
            {
                if(state.Revision!=plan.Revision || Host.SetupBusy || state.Find(plan.AndroidLookup) is not {} manager)
                    throw new InvalidOperationException("The selected environment changed. Check the requirements again.");
                Say("Checking stable SDK packages in a temporary environment…");
                var packages=await Task.Run(()=>AndroidCatalog.Read(manager,token),token);
                Offer(items,action,sdk,packages);
            });
            return;
        }
        if(!plan.HasWork && plan.Notes.Length==0)
        {
            var ready=items.Where(r=>!r.Requirement.Optional && r.Tool!=null).Select(r=>r.Tool!).ToArray();
            if(ready.Length==0){Say("No required tools need changes.");return;}
            OfferTests(ready,true);return;
        }
        actionPlan=plan;plannedRequirements=items.Select(i=>i.Requirement).ToArray();plannedSdk=sdk;
        Review("Review proposed changes",plan.Summary(state),plan.External.Length>0?"Run package manager":"Continue to Installation Center",plan.HasWork?ApplyPlan:null);
    }
    void Review(string title,string text,string label,Func<CancellationToken,Task>? next)
    {
        ReviewTitle.Text=title;ActionPreview.Text=text;ReviewAccept.Content=label;review=next;
        ReviewAccept.Visibility=Show(next!=null);PlanBox.Visibility=Visibility.Visible;Host.TopOfPage();
    }
    async Task ApplyPlan(CancellationToken token)
    {
        var pending=actionPlan??throw new InvalidOperationException("Review the current plan first.");
        if(pending.Revision!=state.Revision || Host.SetupBusy)throw new InvalidOperationException("A related operation changed. Review the current plan again.");
        if(pending.External.Length>0)
        {
            if(!Host.Ask("Start the reviewed package manager operations? They can affect all projects using the selected toolchain."))return;
            var progress=new Progress<string>(s=>Say(s));
            await Task.Run(()=>new DevelopmentRepair(LocalData.Root).Execute(pending,progress,token),token);
            await Discover(ScanMode.Standard,"",token);
            Say("The package manager finished. Package verification and rediscovery completed.");
            if(pending.Setup==null)
            {
                var updated=GoalMatches(plannedRequirements);
                if(updated.All(r=>r.Satisfied || r.Requirement.Optional))
                    OfferTests(updated.Where(r=>r.Satisfied && !r.Requirement.Optional).Select(r=>r.Tool!).ToArray(),true);
                else Review("Remaining requirements",string.Join("\n",updated.Select(r=>r.Label)),"",null);
            }
        }
        if(pending.Setup!=null)
        {
            awaitingInstallation=true;Host.RequestSetup(pending.Setup);
        }
    }
    bool awaitingInstallation;
    Resolution[] GoalMatches(ToolRequirement[] goals)
    {
        var current=plannedSdk==""?state:new DevelopmentState{Instruments=state.Instruments.Where(r=>
            r.Sdk=="" || StringComparer.OrdinalIgnoreCase.Equals(r.Sdk,plannedSdk)).ToList()};
        return DevelopmentResolver.Resolve(current,goals);
    }
    public void AfterInstallation(bool completed)
    {
        loaded=false;
        bool wanted=awaitingInstallation;awaitingInstallation=false;
        if(!wanted || !completed || Busy)return;
        loaded=true;
        Host.Visit(6);
        var goals=plannedRequirements;
        _=Run(async token=>
        {
            await Discover(ScanMode.Standard,"",token);
            var matches=GoalMatches(goals);
            var ready=matches.Where(m=>m.Satisfied && !m.Requirement.Optional).Select(m=>m.Tool!).ToArray();
            if(matches.Any(m=>!m.Satisfied && !m.Requirement.Optional))
            {
                if(matches.Any(r=>!r.Satisfied && !r.Requirement.Optional && AndroidCatalog.Handles(r.Requirement.Id)) &&
                    state.Select("android") is {ActiveAllowed:true})
                    Offer(matches,PlanAction.Install,plannedSdk);
                else Review("Check the remaining requirements",string.Join("\n",matches.Select(m=>m.Label)),"",null);
                Say("Setup finished. Review unresolved requirements before running tests.",true);
                return;
            }
            Say("The selected tools are available. Review the tests for this environment.");
            OfferTests(ready,true);
        });
    }
    void Dismiss(){review=null;PlanBox.Visibility=Visibility.Collapsed;}
    void DismissClick(object sender,RoutedEventArgs e)=>Dismiss();
    async void AcceptClick(object sender,RoutedEventArgs e)
    {
        if(review is not {} action || Busy)return;
        Dismiss();await Run(action);
    }
}
