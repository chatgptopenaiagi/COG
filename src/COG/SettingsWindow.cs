using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Cog;

public partial class MainWindow
{
    private readonly RecoveryEngine recovery=new(LocalData.Root);
    private RecoveryPlan? recoveryPlan;
    private RestorePreview? preview;
    private bool saving;
    private async void ShowRuntimeNotices(object sender,RoutedEventArgs e)
    {
        if(NoticeText.Text.Length!=0)return;
        try
        {
            NoticeText.Text=await Task.Run(()=>
            {
                using var payload=typeof(MainWindow).Assembly.GetManifestResourceStream("Cog.RuntimeNotices");
                if(payload!=null)return new StreamReader(payload).ReadToEnd();
                var sections=new List<string>();
                foreach(string framework in new[]{"Microsoft.NETCore.App","Microsoft.WindowsDesktop.App","BouncyCastle.Cryptography"})
                    foreach(string suffix in new[]{"LICENSE","THIRD-PARTY-NOTICES"})
                    {
                        string file=Path.Combine(AppContext.BaseDirectory,framework+"."+suffix+".txt");
                        if(File.Exists(file) && new FileInfo(file).Length<=4*1024*1024)
                            sections.Add(framework+"\n"+File.ReadAllText(file));
                    }
                return sections.Count==0?"This build uses a separately installed .NET runtime. See the runtime license and notices in that installation.":
                    string.Join("\n\n",sections);
            });
        }
        catch{NoticeText.Text="Runtime notices could not be opened. See the release documentation.";}
    }
    private void ChooseToolClick(object sender,RoutedEventArgs e)
    {
        bool codex=((Button)sender).Tag.ToString()=="Codex";
        var dialog=new OpenFileDialog{Filter=codex?"Windows Codex launcher|*.exe;*.cmd;*.ps1;*.bat;*.js":"PowerShell executable|pwsh.exe"};
        if(dialog.ShowDialog(this)!=true)return;
        if(codex)CodexPathBox.Text=dialog.FileName;else PowerShellPathBox.Text=dialog.FileName;
    }
    private void ChooseBrowserClick(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog{Filter="Browser executable|*.exe"};
        if(dialog.ShowDialog(this)==true)BrowserChoices.Text=dialog.FileName;
    }
    private void BrowserEdited(object sender,TextChangedEventArgs e)
    {
        if(!configured || filling)return;
        browserTimer.Stop();browserTimer.Start();
    }
    private async Task BrowserSelection()
    {
        string path=BrowserChoices.Text.Trim();
        var kind=await Task.Run(()=>Browser.Identify(path));
        if(closing || path!=BrowserChoices.Text.Trim())return;
        if(!StringComparer.OrdinalIgnoreCase.Equals(path,settings.BrowserPath) || kind!=BrowserKind.Chromium)ConfirmUngoogled.IsChecked=false;
        ConfirmUngoogled.Visibility=ShowIf(kind==BrowserKind.Chromium);
        BrowserName.Text=path==""?"Automatic • Microsoft Edge preferred":Browser.Label(kind);
    }
    private void HomeChanged(object sender,RoutedEventArgs e)
    {
        if(!configured || filling)return;
        CodexHomeBox.IsEnabled=FollowChoice.IsChecked!=true;
        if(!CodexHomeBox.IsEnabled)CodexHomeBox.Text=CodexDirectory.Effective;
    }
    private Settings ReadSettings()
    {
        var candidate=settings.Snapshot();
        candidate.CodexPath=CodexPathBox.Text.Trim().Trim('"');
        candidate.PowerShellPath=PowerShellPathBox.Text.Trim().Trim('"');
        candidate.BrowserPath=BrowserChoices.Text.Trim().Trim('"');
        candidate.UngoogledConfirmed=ConfirmUngoogled.Visibility==Visibility.Visible && ConfirmUngoogled.IsChecked==true;
        candidate.FollowHome=FollowChoice.IsChecked==true;
        candidate.CodexHome=candidate.FollowHome?CodexDirectory.Effective:CodexHomeBox.Text.Trim().Trim('"');
        candidate.WorkingDirectory=string.IsNullOrWhiteSpace(ProjectPath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : ProjectPath;
        candidate.PollSeconds=int.Parse(PollBox.Text);
        candidate.MonitorEnabled=MonitorChoice.IsChecked==true;
        candidate.UseMxcSandbox=MxcChoice.IsEnabled && MxcChoice.IsChecked==true;
        candidate.Model=ModelBox.Text.Trim();
        candidate.CodexProfile=ProfileBox.Text.Trim();
        candidate.Reasoning=Value(EffortChoice);
        candidate.TerminalHost=SelectedHost.ToString();
        candidate.NoAlternateScreen=NoAlternate.IsChecked==true;
        return candidate;
    }
    private void ResetClick(object sender,RoutedEventArgs e)
    {
        try{settings=store.Load();LoadControls();_=Refresh(true);}
        catch{Error("Saved preferences could not be loaded. Use Recovery to repair the COG profile.");}
    }
    private void RecoveryNavigate(object sender,RoutedEventArgs e)
    {
        Navigation.SelectedIndex=9;
        if(FindingsList.SelectedItem is HealthFinding {Recovery:{} selected})RecipeChoice.SelectedItem=selected;
        else if(report?.Findings.FirstOrDefault(f=>f.Recovery.HasValue)?.Recovery is {} first)RecipeChoice.SelectedItem=first;
    }
    private void RecipeChanged(object sender,SelectionChangedEventArgs e)
    {
        if(RecoveryPreview==null)return;
        recoveryPlan=null;ApplyRecoveryButton.IsEnabled=false;
        if(RecipeChoice.SelectedItem is RecoveryRecipe recipe)RecoveryPreview.Text=RecoveryEngine.Describe(recipe);
    }
    private async Task<RecoveryPlan?> Prepare(RecoveryRecipe recipe)
    {
        try
        {
            var next=ReadSettings();
            if(recipe==RecoveryRecipe.WorkspacePermissions)
            {
                if(caps?.Has("sandbox probe")!=true || next.CodexPath!=cli?.Path || next.PowerShellPath!=(shell?.Path??""))
                {
                    Error("Verify Codex sandbox support and PowerShell before requesting an MXC check.");return null;
                }
                next.UseMxcSandbox=true;
            }
            if(next.UseMxcSandbox && recipe!=RecoveryRecipe.WorkspacePermissions && !settings.UseMxcSandbox)
            {
                Error("Verify the requested MXC backend with the WorkspacePermissions recipe first.");return null;
            }
            var plan=await Task.Run(()=>recovery.Prepare(recipe,next)).WaitAsync(TimeSpan.FromSeconds(6));
            return plan;
        }
        catch {Error("Use absolute tool paths, an existing project, valid model and profile identifiers, and a 30–3600 second interval.");return null;}
    }
    private async void SaveSettingsClick(object sender,RoutedEventArgs e)
    {
        if(saving)return;
        var plan=await Prepare(MxcChoice.IsEnabled && MxcChoice.IsChecked==true?RecoveryRecipe.WorkspacePermissions:RecoveryRecipe.DamagedSettings);
        if(plan!=null)await Apply(plan);
    }
    private async void PrepareRecoveryClick(object sender,RoutedEventArgs e)
    {
        var recipe=(RecoveryRecipe)RecipeChoice.SelectedItem;
        recoveryPlan=await Prepare(recipe);
        if(recoveryPlan==null || !Equals(RecipeChoice.SelectedItem,recipe))return;
        var finding=report?.Findings.FirstOrDefault(f=>f.Recovery==recipe);
        RecoveryPreview.Text=(finding?.Explanation??"No matching failure in the latest check.")+"\n\n"+recoveryPlan.Explanation+"\n\n"+recoveryPlan.Preview;
        ApplyRecoveryButton.IsEnabled=true;RecoveryOutcome.Text="Preview ready. No changes made.";
    }
    private async void ApplyRecoveryClick(object sender,RoutedEventArgs e)
    {
        if(recoveryPlan!=null)await Apply(recoveryPlan);
    }
    private async Task Apply(RecoveryPlan plan)
    {
        if(saving)return;
        if(plan.Recipe==RecoveryRecipe.CodexLogin)
        {
            if(!LoginMode.Items.Contains(DeviceMethod)){Error("Device sign-in is unavailable on this CLI.");return;}
            Navigation.SelectedIndex=5;LoginMode.SelectedItem=DeviceMethod;LoginClick(this,new RoutedEventArgs());return;
        }
        if(plan.Recipe==RecoveryRecipe.GithubLogin){Navigation.SelectedIndex=11;GithubLoginClick(this,new RoutedEventArgs());return;}
        string changes;
        try{changes=string.Join("\n",SettingsStore.Diff(store.Load(),plan.Candidate));}catch{changes="The prior COG settings could not be decoded. An encrypted copy will be retained.";}
        if(!Confirm(plan.Explanation+"\n\n"+plan.Preview+"\n\n"+changes+"\n\nAuthorize this change?"))return;
        saving=true;ApplyRecoveryButton.IsEnabled=false;
        try
        {
            StatusBar.Text="Verifying the selected settings…";
            history.Add(DiagnosticCategory.Recovery,DiagnosticOutcome.Started);
            var outcome=await Task.Run(()=>recovery.Execute(plan,true,lifetime.Token));
            history.Add(DiagnosticCategory.Recovery,outcome.Recovered?DiagnosticOutcome.Completed:outcome.RolledBack?DiagnosticOutcome.RolledBack:DiagnosticOutcome.Failed);
            RecoveryOutcome.Text=outcome.Explanation;
            if(!outcome.Recovered){Error(outcome.Explanation);return;}
            if(plan.Recipe==RecoveryRecipe.Startup)previousStartupFailed=false;
            await ReloadProfile();
            Event(Activity.SettingsSaved,outcome.Explanation);
        }
        catch{Error("The change could not be verified. Review the saved preferences and encrypted backups.");}
        finally{saving=false;recoveryPlan=null;}
    }
    private async Task ReloadProfile()
    {
        readiness.Cancel();revision++;firstRun=true;
        settings=await Task.Run(store.Load);
        unverifiedSettings="";cli=shell=null;caps=null;auth=null;report=null;channel=null;release=null;infrastructure=null;
        permission=WorkspacePermission.Unknown;
        ClearInventory();LoadControls();await Refresh(true);
    }
    private void RefreshBackups()
    {
        try{BackupChoice.ItemsSource=store.Backups();}
        catch{BackupHash.Text="Cannot read the backup folder.";}
    }
    private async void BackupSettingsClick(object sender,RoutedEventArgs e)
    {
        try
        {
            var backup=await Task.Run(store.Backup);RefreshBackups();
            if(backup!=null){BackupChoice.SelectedItem=backup;StatusBar.Text="Saved an encrypted and checksummed backup.";}
            else StatusBar.Text="Save your COG preferences first.";
        }
        catch{Error("Cannot create a verified COG backup.");}
    }
    private void ExportSettingsClick(object sender,RoutedEventArgs e)
    {
        var dialog=new SaveFileDialog{Filter="Nonsecret preferences|*.json",FileName="COG-preferences.json"};
        if(dialog.ShowDialog(this)!=true)return;
        try
        {
            using var stream=new FileStream(dialog.FileName,FileMode.CreateNew,FileAccess.Write);
            stream.Write(System.Text.Encoding.UTF8.GetBytes(SettingsStore.Export(settings)));
            StatusBar.Text="Preferences exported without paths, account details or free-form values.";
        }
        catch{Error("Choose a new, writable JSON filename.");}
    }
    private async void BackupChanged(object sender,SelectionChangedEventArgs e)
    {
        preview=null;RestoreButton.IsEnabled=false;BackupHash.Text="";ChangesList.ItemsSource=null;
        if(BackupChoice.SelectedItem is not string source)return;
        try
        {
            var result=await Task.Run(()=>store.Preview(source));
            if(!Equals(BackupChoice.SelectedItem,source))return;
            preview=result;
            BackupHash.Text=(result.Legacy?"Legacy backup • DPAPI verified • computed SHA-256 ":"Verified SHA-256 ")+result.Sha256+
                (result.Changes.Length==0?"\nNo differences from saved settings.":"");
            ChangesList.ItemsSource=result.Changes;RestoreButton.IsEnabled=result.Changes.Length>0;
        }
        catch{BackupHash.Text="Cannot preview this backup. Check its checksum, account and settings format.";}
    }
    private async void RestoreSettingsClick(object sender,RoutedEventArgs e)
    {
        if(saving || preview is not {} choice)return;
        var changes=ChangesList.SelectedItems.Cast<SettingChange>().ToArray();
        if(changes.Length==0){StatusBar.Text="Choose at least one field to restore.";return;}
        if(!Confirm("Restore only these COG fields? Current preferences will be backed up first.\n\n"+string.Join("\n",changes.Select(c=>c.ToString()))))return;
        try
        {
            saving=true;await Task.Run(()=>store.RestoreSelected(choice,changes.Select(c=>c.Name),true));
            await ReloadProfile();StatusBar.Text="Selected preferences restored.";
        }
        catch {Error("Restore refused. Check for changes since the preview, missing directories or a checksum mismatch.");}
        finally {saving=false;}
    }
}
