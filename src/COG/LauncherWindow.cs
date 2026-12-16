using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Activity=Cog.Activity;

namespace Cog;

public partial class MainWindow
{
    private readonly ProjectHistory projects=new(LocalData.Root);
    private int previewRevision;
    private bool preparingLaunch;
    private static string Value(ComboBox box)=>box.SelectedIndex<=0?"":(box.SelectedItem as string??"");
    private static void Choices(ComboBox target,IEnumerable<string> options,string? preferred,string prompt="Use Codex default")
    {
        string[] values=[prompt,..options.Distinct()];
        target.ItemsSource=values;target.SelectedIndex=Math.Max(0,Array.IndexOf(values,preferred));
    }
    private void SetHosts()
    {
        var current=HostChoice.SelectedItem?.ToString();
        List<string> hosts=["Automatic"];
        if(LauncherShell!="")hosts.Add("PowerShell");
        if(File.Exists(Processes.CommandPrompt) && !SelectedLauncherPath.EndsWith(".ps1",StringComparison.OrdinalIgnoreCase))hosts.Add("CommandPrompt");
        if(terminal!=null && !SelectedLauncherPath.EndsWith(".ps1",StringComparison.OrdinalIgnoreCase))hosts.Add("WindowsTerminal");
        HostChoice.ItemsSource=hosts;
        string pick=firstRun||current==null?settings.TerminalHost:current;
        HostChoice.SelectedIndex=Math.Max(0,hosts.IndexOf(pick));
    }
    private void ResetAccess()
    {
        AutoReview.IsChecked=Bypass.IsChecked=false;
        if(LauncherCapabilities is not {} active)
        {
            Choices(SandboxChoice,[],"");Choices(ApprovalChoice,[],"");return;
        }
        var defaults=LaunchPlan.Defaults(active);
        Choices(SandboxChoice,active.Sandboxes,defaults.Sandbox);
        Choices(ApprovalChoice,active.Approvals,defaults.Approval);
    }
    private void ApplyCapabilities(bool initialize)
    {
        bool old=filling;filling=true;
        try
        {
            var active=LauncherCapabilities;
            bool supports(string name)=>active?.Option(name)==true;
            bool has(string name)=>active?.Has(name)==true;
            string model=initialize?settings.Model:ModelBox.Text;
            string profile=initialize?settings.CodexProfile:ProfileBox.Text;
            ModelBox.IsEnabled=supports("--model");
            ModelBox.ItemsSource=active?.Models.Select(m=>m.Name).ToArray();
            ModelBox.Text=ModelBox.IsEnabled?model:"";
            ProfileBox.IsEnabled=supports("--profile");
            ProfileBox.Text=ProfileBox.IsEnabled?profile:"";
            if(initialize || SandboxChoice.ItemsSource==null || ApprovalChoice.ItemsSource==null)ResetAccess();
            NoAlternate.IsEnabled=supports("--no-alt-screen");
            NoDaemon.IsEnabled=supports("--no-daemon");
            if(!NoDaemon.IsEnabled)NoDaemon.IsChecked=false;
            if(initialize || !NoAlternate.IsEnabled) NoAlternate.IsChecked=NoAlternate.IsEnabled && settings.NoAlternateScreen;
            Bypass.Visibility=ShowIf(supports("--dangerously-bypass-approvals-and-sandbox"));
            AutoReview.Visibility=ShowIf(supports("--approve-for-me"));
            if(!supports("--approve-for-me"))AutoReview.IsChecked=false;
            if(!supports("--dangerously-bypass-approvals-and-sandbox"))Bypass.IsChecked=false;
            MxcChoice.IsEnabled=InspectPermission.IsEnabled=caps?.Has("sandbox probe")==true;
            HomeResume.IsEnabled=ResumeButton.IsEnabled=has("resume");
            ForkButton.IsEnabled=has("fork");LastButton.IsEnabled=has("resume --last");
            RefreshSessions.IsEnabled=has("thread/list");
            SessionIdBox.IsEnabled=has("resume id") || has("fork id");
            PluginButton.IsEnabled=caps?.Has("plugin json")==true;McpButton.IsEnabled=caps?.Has("mcp json")==true;
            FeatureButton.IsEnabled=caps?.Has("features list")==true;
            ConfigureAuth();SetHosts();DevelopmentPane.RefreshGuidance();ApplyScopeOptions();
            string effort=Value(EffortChoice);
            if(initialize || firstRun && effort=="" && model==settings.Model)effort=settings.Reasoning;
            UpdateEfforts(effort);
            LaunchLimit.Text=active==null?"Check the Codex executable to discover available options.":
                "Blank model and profile fields use Codex defaults. Listed models come from the CLI bundle. Account support can vary.";
            if(boundLaunch!=null)LaunchLimit.Text="Development selection • "+boundLaunch.Installation.Path+
                "\nSettings, sign-in and updates still use the standard CLI. "+LaunchLimit.Text;
            var missing=new List<string>();
            if(!ModelBox.IsEnabled)missing.Add("model");
            if(!ProfileBox.IsEnabled)missing.Add("profile");
            if(!NoAlternate.IsEnabled)missing.Add("scrollback");
            if(!has("reasoning"))missing.Add("reasoning");
            if(missing.Count>0) LaunchLimit.Text+=" Unverified options are disabled ("+string.Join(", ",missing)+").";
        }
        finally {filling=old;}
        OptionChanged(this,new RoutedEventArgs());
    }
    private void ModelEdited(object sender,TextChangedEventArgs e)
    {
        if(!configured || filling)return;
        UpdateEfforts(Value(EffortChoice));SchedulePreview();
    }
    private void UpdateEfforts(string desired)
    {
        var matching=LauncherCapabilities?.Models.FirstOrDefault(m=>m.Name==ModelBox.Text);
        bool supported=matching?.Efforts.Length>0 && LauncherCapabilities?.Has("reasoning")==true;
        EffortChoice.IsEnabled=supported;
        Choices(EffortChoice,supported?matching!.Efforts:[],desired,supported?"Use model default":"Select a listed model");
    }
    private void OptionChanged(object sender,RoutedEventArgs e)
    {
        if(!configured || filling)return;
        if(sender==Bypass && Bypass.IsChecked==true)AutoReview.IsChecked=false;
        if(sender==AutoReview && AutoReview.IsChecked==true)Bypass.IsChecked=false;
        bool bypass=settings.ExpertMode && Bypass.IsChecked==true;
        bool automatic=settings.ExpertMode && AutoReview.IsChecked==true;
        SandboxChoice.IsEnabled=!bypass && !automatic && LauncherCapabilities?.Sandboxes.Length>0;
        ApprovalChoice.IsEnabled=!bypass && !automatic && LauncherCapabilities?.Approvals.Length>0;
        AccessText.Text=bypass?"All sandbox and approval checks will be bypassed. Use only in an externally isolated environment.":
            automatic?"Codex uses workspace write with automatic review of approval requests.":
            LaunchPlan.ExplainSandbox(Value(SandboxChoice))+" "+LaunchPlan.ExplainApproval(Value(ApprovalChoice));
        SchedulePreview();
    }
    private void ProjectEdited(object sender,TextChangedEventArgs e)
    {
        if(!configured)return;
        SessionFolder.Text="Current project   "+WorkingPath.Text;
        DevelopmentPane.ProjectChanged(ProjectPath);
        ReloadDevelopmentScope();
        SchedulePreview();
    }
    private void SchedulePreview()
    {
        if(!configured || closing)return;
        previewRevision++;
        previewTimer.Stop();previewTimer.Start();
    }
    private Settings LaunchSettings(SessionAction action)
    {
        var copy=DevelopmentLaunch.ForLaunch(settings,developmentScope);
        copy.WorkingDirectory=WorkingPath.Text.Trim().Trim('"');
        copy.Model=action==SessionAction.New && ModelBox.IsEnabled?ModelBox.Text.Trim():"";
        copy.CodexProfile=action==SessionAction.New && ProfileBox.IsEnabled && settings.ExpertMode?ProfileBox.Text.Trim():"";
        copy.Reasoning=action==SessionAction.New && settings.ExpertMode && EffortChoice.IsEnabled?Value(EffortChoice):"";
        copy.NoAlternateScreen=NoAlternate.IsEnabled && NoAlternate.IsChecked==true && (action==SessionAction.New || LauncherCapabilities?.Has(action.ToString().ToLowerInvariant()+" --no-alt-screen")==true);
        copy.UseMxcSandbox=action==SessionAction.New && settings.UseMxcSandbox && Value(SandboxChoice)=="workspace-write" && LauncherCapabilities?.Has("sandbox probe")==true &&
            Bypass.IsChecked!=true && AutoReview.IsChecked!=true;
        return copy;
    }
    private HostMode SelectedHost=>Enum.TryParse<HostMode>(HostChoice.SelectedItem?.ToString(),out var host)?host:HostMode.Automatic;
    private LaunchOptions Options(SessionAction action,string id="",bool last=false)
    {
        if(action!=SessionAction.New) return new(action,id,last,Host:SelectedHost);
        bool bypass=settings.ExpertMode && Bypass.IsChecked==true;
        bool automatic=settings.ExpertMode && AutoReview.IsChecked==true;
        return new(action,Sandbox:bypass||automatic?"":Value(SandboxChoice),Approval:bypass||automatic?"":Value(ApprovalChoice),
            Host:SelectedHost,Bypass:bypass,AutomaticReview:automatic,
            NoDaemon:settings.ExpertMode && NoDaemon.IsEnabled && NoDaemon.IsChecked==true);
    }
    private async Task<LaunchPlan> Plan(SessionAction action,string id="",bool last=false)
    {
        var set=LauncherCapabilities??throw new InvalidOperationException("No verified Codex command is selected.");
        var copy=LaunchSettings(action);
        var options=Options(action,id,last);
        var scope=developmentScope;
        return await Task.Run(()=>
        {
            var plan=LaunchPlan.Create(copy,set,options);
            return scope==null?plan:plan.WithEnvironment(scope);
        }).WaitAsync(TimeSpan.FromSeconds(5));
    }
    private async Task Preview(bool expand,bool copy=false)
    {
        int sequence=++previewRevision;
        try
        {
            var plan=await Plan(SessionAction.New);
            if(sequence!=previewRevision || closing)return;
            CommandLine.Text="codex "+string.Join(" ",plan.Arguments.Select(Processes.QuotePs));
            ProjectHint.Text=ScopeMessage();
            TerminalPreview.Text=plan.CopyCommand;
            if(expand)TerminalPreview.Visibility=Visibility.Visible;
            if(copy)Copy(plan.CopyCommand,"PowerShell command copied.");
        }
        catch
        {
            if(sequence!=previewRevision)return;
            CommandLine.Text=LauncherCli==null?"Checking Codex CLI…":"Check the folder, selected terminal and launch options.";
            TerminalPreview.Clear();
            if(LauncherCli!=null)ProjectHint.Text="Check the project path and launch options.";
        }
    }
    private async void PreviewTerminalClick(object sender,RoutedEventArgs e)=>await Preview(true);
    private async void CopyCommandClick(object sender,RoutedEventArgs e)=>await Preview(true,true);

    // Independent fast path: neither Guardian nor login nor a browser is a prerequisite.
    private async Task<bool> VerifyForAction()
    {
        if(cli==null || caps==null)
        {
            StatusBar.Text="Checking the Codex executable for this action…";
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            var copy=settings.Snapshot();
            try
            {
                var result=await Task.Run(async ()=>
                {
                    foreach(var item in Discovery.QuickCandidates(copy.CodexPath,copy.CodexHome).DistinctBy(x=>x.Path,StringComparer.OrdinalIgnoreCase))
                    {
                        var probe=await Discovery.Verify(item,copy,timeout.Token,automatic:true);
                        if(probe.Install.Eligible)return probe;
                    }
                    throw new InvalidOperationException();
                },timeout.Token).WaitAsync(timeout.Token);
                if(cli==null)_=Adopt(result.Install,result.Help,false,null);
            }
            catch {if(cli==null){Error("Codex did not answer its version and help checks. Select a working launcher under Expert → Settings or retry.");return false;}}
        }
        if(cli==null || caps==null || closing)return false;
        var previous=cli;
        var snapshot=settings.Snapshot();
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(40));
        var token=limit.Token;
        StatusBar.Text="Rechecking the selected Codex CLI…";
        IProgress<string> retry=new Progress<string>(option=>{
            if(!closing && !token.IsCancellationRequested)
                StatusBar.Text="Codex is taking longer to start. Retrying "+option+" once…";
        });
        (Installation Install,string Help,string Identity) resultNow;
        try
        {
            resultNow=await Task.Run(async ()=>
            {
                var item=Discovery.Classify(snapshot.CodexPath,"Launch")??throw new InvalidOperationException();
                var value=await Discovery.Verify(item,snapshot,token,automatic:true,retrying:retry.Report,recheck:true);
                return (value.Install,value.Help,value.Install.Eligible?CapabilityEngine.Identity(value.Install,value.Help):"");
            },token).WaitAsync(token);
        }
        catch(OperationCanceledException) when(closing){return false;}
        catch(OperationCanceledException)
        {
            Error("Codex did not answer in time. Retry when the computer is less busy or check the launcher in Diagnostics.");
            return false;
        }
        catch
        {
            if(!closing)_=CheckCli(true,revision);
            Error("COG could not recheck the selected launcher. Refresh Diagnostics or choose a working file in Installation Center.");
            return false;
        }
        if(closing)return false;
        if(cli?.Path!=previous.Path || settings.CodexPath!=snapshot.CodexPath || caps==null)
        {
            StatusBar.Text="The selected launcher changed. Review it and try again.";
            return false;
        }
        if(!resultNow.Install.Eligible)
        {
            _=CheckCli(true,revision);
            Error("Could not verify the selected Codex CLI. "+resultNow.Install.Detail+
                "\nCOG is checking available installations. Review the selection before trying again.");
            return false;
        }
        if(resultNow.Install.Version!=previous.Version || caps.Identity!="" && caps.Identity!=resultNow.Identity)
        {
            caps=null;
            _=Adopt(resultNow.Install,resultNow.Help,true,previous);
            StatusBar.Text="Codex changed. Review the refreshed launch options and try again.";
            return false;
        }
        StatusBar.Text="Codex CLI "+resultNow.Install.Version+" verified.";
        return true;
    }
    private async Task Launch(SessionAction action,string id="",bool last=false)
    {
        if(preparingLaunch)return;
        preparingLaunch=true;
        try
        {
            if(!await VerifyLauncher())return;
            var selected=LauncherCli;
            var plan=await Plan(action,id,last);
            string label=action switch {SessionAction.Resume=>"Resume a session",SessionAction.Fork=>"Fork a session",_=>"Open Codex CLI"};
            string explanation=plan.Explanation;
            if(boundLaunch!=null)explanation+="\nLauncher   "+boundLaunch.Installation.Path;
            if(action!=SessionAction.New)explanation+=" Saved working roots and permissions are left to Codex.";
            string preview="codex "+string.Join(" ",plan.Arguments.Select(Processes.QuotePs));
            if(!Confirm($"{label} in a separate terminal?\n\n{plan.Start.WorkingDirectory}\n\n{preview}\n\n{explanation}\n\nNo Windows elevation is requested."))return;
            if(plan.Sensitive && !Confirm("Confirm this one-time access choice.\n\n"+explanation))return;
            if(closing || updateInProgress)return;
            if(selected?.Path!=LauncherCli?.Path || selected?.Version!=LauncherCli?.Version ||
               !ReferenceEquals(plan.Environment,developmentScope) || !StringComparer.OrdinalIgnoreCase.Equals(ProjectPath,plan.Start.WorkingDirectory))
            {
                StatusBar.Text="Launch selection changed. Review it and try again.";return;
            }
            if(plan.Environment!=null && !await RevalidateScope(plan.Environment))return;
            var process=await Task.Run(()=>
            {
                plan.RecheckPrograms();
                lifetime.Token.ThrowIfCancellationRequested();
                return Process.Start(plan.Start);
            });
            if(process==null)throw new InvalidOperationException();
            process.Dispose();ResetAccess();SchedulePreview();
            Event(Activity.TerminalOpened,"Codex terminal started. Closing COG leaves it running.");
            try {projects.Update(plan.Start.WorkingDirectory);RefreshProjects();} catch{StatusBar.Text+=" Could not save project history.";}
        }
        catch(InvalidOperationException){Error("Could not verify these launch options. Check the project, session ID and installed CLI capabilities.");}
        catch(Exception){Error("Could not start Codex. Check the executable, project folder and terminal selection.");}
        finally {preparingLaunch=false;}
    }
    private async void TerminalClick(object sender,RoutedEventArgs e)=>await Launch(SessionAction.New);
    private async void ResumeClick(object sender,RoutedEventArgs e)=>await Launch(SessionAction.Resume,sender==HomeResume?"":SessionIdBox.Text.Trim());
    private async void LastClick(object sender,RoutedEventArgs e)=>await Launch(SessionAction.Resume,last:true);
    private async void ForkClick(object sender,RoutedEventArgs e)=>await Launch(SessionAction.Fork,SessionIdBox.Text.Trim());

    private string ProjectPath=>WorkingPath.Text.Trim().Trim('"');
    private void ChooseWorkingClick(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFolderDialog{Title="Choose a project folder"};
        if(dialog.ShowDialog(this)==true)WorkingPath.Text=dialog.FolderName;
    }
    private void RefreshProjects()
    {
        try
        {
            var entries=projects.Read();
            var items=entries.Select(p=>new{p.Directory,p.Opened,p.Favorite,Name=Path.GetFileName(p.Directory) is {Length:>0} name?name:p.Directory,
                When=p.Opened?.ToLocalTime().ToString("MMM d")??""}).ToArray();
            var recent=items.Where(p=>p.Opened!=null).OrderByDescending(p=>p.Opened).ToArray();
            HomeRecent.ItemsSource=recent.Take(4);
            EmptyRecent.Visibility=ShowIf(recent.Length==0);
            Recents.ItemsSource=recent;
            Favorites.ItemsSource=items.Where(i=>i.Favorite);
            FavoriteHint.Visibility=ShowIf(!items.Any(i=>i.Favorite));
        }
        catch {StatusBar.Text="Project history could not be opened. Existing data was preserved.";}
    }
    private void ProjectSelected(object sender,SelectionChangedEventArgs e)
    {
        if(sender is not ListBox list || list.SelectedItem==null)return;
        list.SelectedValuePath="Directory";
        if(list.SelectedValue is string path)WorkingPath.Text=path;
        if(list==Favorites)Recents.SelectedIndex=-1;else Favorites.SelectedIndex=-1;
    }
    private void HomeProjectClick(object sender,SelectionChangedEventArgs e)
    {
        ProjectSelected(sender,e);HomeRecent.SelectedIndex=-1;
    }
    private async void FavoriteClick(object sender,RoutedEventArgs e)
    {
        string path=ProjectPath;
        try
        {
            if(!Path.IsPathFullyQualified(path) || !await Task.Run(()=>Directory.Exists(path)).WaitAsync(TimeSpan.FromSeconds(4)))throw new ArgumentException();
            projects.Update(path,true);RefreshProjects();StatusBar.Text="Saved to favorite projects.";
        }
        catch{Error("Select an accessible absolute project folder.");}
    }
    private void UnfavoriteClick(object sender,RoutedEventArgs e)
    {
        try{projects.Update(ProjectPath,false);RefreshProjects();}
        catch{Error("Select an existing favorite first.");}
    }
    private void ForgetClick(object sender,RoutedEventArgs e)
    {
        if(!Confirm("Forget this project in COG? No files will be removed.\n\n"+ProjectPath))return;
        try{projects.Update(ProjectPath,remove:true);RefreshProjects();}
        catch{Error("The project list could not be updated.");}
    }
    private async Task OpenFolder(string path)
    {
        try
        {
            await Task.Run(()=>
            {
                if(!Path.IsPathFullyQualified(path) || !Directory.Exists(path))throw new DirectoryNotFoundException();
                Process.Start(new ProcessStartInfo(path){UseShellExecute=true,Verb="open"})?.Dispose();
            });
        }
        catch{Error("Choose an accessible project directory.");}
    }
    private async void OpenFolderClick(object sender,RoutedEventArgs e)=>await OpenFolder(ProjectPath);
    private async void OpenTerminalClick(object sender,RoutedEventArgs e)
    {
        try{if(await ConfirmScope())await DevelopmentTerminal(developmentScope,null);}
        catch{Error("Choose an accessible folder and an available terminal. Check the selected development tools.");}
    }
    internal async Task DevelopmentTerminal(ScopedEnvironment? scope,HostMode? host)
    {
        string directory=ProjectPath;
            var selectedShell=scope?.Tools.FirstOrDefault(t=>t.Id=="powershell")?.Path??shell?.Path;
            if(scope!=null)await Task.Run(()=>scope.Recheck(lifetime.Token),lifetime.Token);
            if(!Path.IsPathFullyQualified(directory) || !await Task.Run(()=>Directory.Exists(directory)).WaitAsync(TimeSpan.FromSeconds(5)))throw new DirectoryNotFoundException();
            var mode=host??SelectedHost;
            var info=mode switch {
                HostMode.WindowsTerminal when terminal!=null && !directory.Contains(';')=>Processes.StartInfo(terminal,"-w","new","new-tab","--inheritEnvironment","-d",directory),
                HostMode.WindowsTerminal=>throw new InvalidOperationException(),
                HostMode.CommandPrompt=>Processes.StartInfo(Processes.CommandPrompt,"/d"),
                _ when selectedShell!=null=>Processes.StartInfo(selectedShell,"-NoLogo","-NoProfile"),
                HostMode.PowerShell=>throw new InvalidOperationException("Select an available PowerShell installation."),
                _=>Processes.StartInfo(Processes.CommandPrompt,"/d")
            };
            info.CreateNoWindow=false;info.WorkingDirectory=directory;
            Processes.PrepareConsole(info);
            scope?.Apply(info);
            if(closing || ProjectPath!=directory)throw new OperationCanceledException();
            await Task.Run(()=>
            {
                if(mode==HostMode.WindowsTerminal ? !LauncherIdentity.IsTerminal(info.FileName) :
                    !StringComparer.OrdinalIgnoreCase.Equals(info.FileName,Processes.CommandPrompt) &&
                    !LauncherIdentity.Approved(ToolId.PowerShell,info.FileName,scope))throw new InvalidOperationException();
                lifetime.Token.ThrowIfCancellationRequested();
                using var terminalProcess=Process.Start(info)??throw new InvalidOperationException();
            });
            Event(Activity.TerminalOpened,"Project terminal opened.");
    }

    private string? nextCursor;
    private void ClearInventory()
    {
        SessionList.ItemsSource=null;
        nextCursor=null;NextPage.Visibility=Visibility.Collapsed;
        SessionMetadata.Text="";SessionIdBox.Text="";
    }
    private async Task ListSessions(string? cursor)
    {
        var scope=developmentScope;
        if(LauncherCapabilities is not {} snapshot || !snapshot.Has("thread/list"))
        {
            SessionNote.Text="Use the official picker. This CLI has no verified stdio session listing.";return;
        }
        if(scope!=null && !await RevalidateScope(scope))return;
        var copy=DevelopmentLaunch.ForLaunch(settings,scope);
        SessionNote.Text="Requesting saved sessions from Codex…";
        await Check(Instrument.Sessions,18,token=>SessionInventory.List(LauncherIdentity.CheckedSelection(copy,scope),snapshot,cursor,token),page=>
        {
            if(!ReferenceEquals(scope,developmentScope) || LauncherCapabilities?.Path!=snapshot.Path)
                return (InstrumentState.CANCELLED,"The launcher changed. Refresh sessions.");
            ClearInventory();
            SessionList.ItemsSource=page.Sessions;
            nextCursor=page.Next;
            NextPage.Visibility=ShowIf(nextCursor!=null);
            SessionNote.Text=page.Sessions.Length==0?"No saved sessions on this page. You can still open the official picker.":
                $"{page.Sessions.Length} records on this page. A server state describes this inventory connection only.";
            return (InstrumentState.AVAILABLE,$"{page.Sessions.Length} saved sessions on this page");
        });
        if(readiness[Instrument.Sessions].State!=InstrumentState.AVAILABLE)
            SessionNote.Text="Inventory unavailable. Clear the ID and use the official Resume or Fork picker.";
        await RefreshProcesses();
    }
    private async void InventoryClick(object sender,RoutedEventArgs e)=>await ListSessions(null);
    private async void MoreSessionsClick(object sender,RoutedEventArgs e)=>await ListSessions(nextCursor);
    private void SessionSelected(object sender,SelectionChangedEventArgs e)
    {
        if(SessionList.SelectedItem is not SessionInfo session)return;
        SessionIdBox.Text=session.Id;SessionMetadata.Text=session.Summary;
    }
    private void ClearSelectionClick(object sender,RoutedEventArgs e)
    {
        SessionList.SelectedIndex=-1;SessionIdBox.Text=SessionMetadata.Text="";
    }
    private void CopyIdClick(object sender,RoutedEventArgs e)
    {
        if(Guid.TryParseExact(SessionIdBox.Text.Trim(),"D",out var id))Copy(id.ToString(),"Session ID copied.");
        else StatusBar.Text="Select a saved session or enter a UUID.";
    }
    private async void SessionProjectClick(object sender,RoutedEventArgs e)
    {
        if(SessionList.SelectedItem is SessionInfo session)await OpenFolder(session.Directory);
        else StatusBar.Text="Select a session with an available project folder.";
    }
    private async void ProcessesClick(object sender,RoutedEventArgs e)=>await RefreshProcesses();
    private async Task RefreshProcesses()
    {
        try
        {
            var basic=await Task.Run(CodexProcesses.Snapshot);
            if(closing)return;
            RenderProcesses(basic);
            var detailed=await Task.Run(()=>CodexProcesses.DetailedSnapshot(lifetime.Token));
            if(!closing && ReferenceEquals(basic,running))RenderProcesses(detailed);
        }
        catch{ProcessSummary.Text="The process list is unavailable.";running=null;RenderUpdate();}
    }
    private void RenderProcesses(CodexProcess[] items)
    {
        running=items;
        ProcessSummary.Text=items.Length==0?"No local Codex processes detected":CodexProcesses.Summary(items);
        ProcessList.Text=string.Join("\n",items.Select(i=>i.Display));
        UpdateProcesses.Text=ProcessSummary.Text;RenderUpdate();
    }
}
