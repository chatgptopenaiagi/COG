using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Cog;

public partial class MainWindow
{
    bool welcome,requestingPlan;
    string WelcomeMarker=>Path.Combine(LocalData.Root,"state","welcome-complete");
    internal CancellationToken ClosingToken=>lifetime.Token;
    internal void NoteSetup(string value){if(!closing)StatusBar.Text=value;}
    internal Settings SetupSettings()=>settings.Snapshot();
    internal string AuthenticationLabel=>auth?.Message??"Sign-in not checked";
    internal bool Ask(string text)=>Confirm(text);
    internal void Visit(int page){Navigation.SelectedIndex=page;}
    internal void TopOfPage()=>PageScroll.ScrollToTop();
    internal Task RefreshLocal()=>Refresh(true);
    internal IReadOnlyDictionary<ToolId,ToolStatus> VerifiedTools()
    {
        Dictionary<ToolId,ToolStatus> table=[];
        void Add(ToolId id,Installation? item)
        {
            if(item?.Eligible==true)
                table[id]=new(id,Health.Verified,item.Version,item.Path,item.Channel is Distribution.Npm or Distribution.WindowsPackage?
                    Ownership.PackageManager:SetupInspection.Owner(item.Path),item.Detail,Verified:DateTimeOffset.UtcNow,Source:item.Source);
        }
        Add(ToolId.Codex,cli);Add(ToolId.PowerShell,shell);
        return table;
    }
    internal void Link(string address)
    {
        try
        {
            if(!Uri.TryCreate(address,UriKind.Absolute,out var uri) || uri.Scheme!="https" || uri.UserInfo.Length!=0 ||
                !uri.IsDefaultPort)throw new InvalidOperationException();
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true})?.Dispose();
        }
        catch{Error("Windows could not open this HTTPS page. Check the default browser.");}
    }
    void StartSetup()
    {
        welcome=!File.Exists(store.FilePath) && !File.Exists(WelcomeMarker);
        if(welcome)Visit(14);
        _=NotifyOnStart();
    }
    async Task NotifyOnStart()
    {
        try
        {
            var install=await Task.Run(()=>new InstallStore().Load());
            if(!closing && !welcome && install.NotifyUpdates)await SetupPane.CheckUpdates(true);
        }
        catch{} // Optional private inventory and notifications never gate launch.
    }
    internal void CompleteWelcome()
    {
        if(!welcome)return;
        welcome=false;
        try{InstallFiles.DirectorySafe(Path.GetDirectoryName(WelcomeMarker)!);LocalData.AtomicWrite(WelcomeMarker,[]);}
        catch{StatusBar.Text="Could not remember the welcome choice in this profile.";}
    }
    internal async void RequestSetup(InstallRequest request)
    {
        requestingPlan=true;
        try{Visit(14);}
        finally{requestingPlan=false;}
        if(SetupPane.Busy){NoteSetup("A setup operation is still running. Wait for it to finish or cancel it first.");return;}
        await SetupPane.Prepare(request);
    }
    internal async Task InstallationChanged(IEnumerable<ToolId> ids)
    {
        DevelopmentPane.InvalidateScan();
        var changed=ids.ToArray();
        if(changed.Contains(ToolId.Codex))settings.CodexPath=CodexPathBox.Text=InstallStore.Preferred(ToolId.Codex)??"";
        if(changed.Contains(ToolId.PowerShell))settings.PowerShellPath=PowerShellPathBox.Text=InstallStore.Preferred(ToolId.PowerShell)??"";
        await Refresh(true);
        ReloadDevelopmentScope();
    }
    internal async Task HandoffSetup(string setup,PackageRelease release)
    {
        if(!Confirm($"The verified COG {release.Version} setup is ready. Close this COG window and open the installer?\nRunning Codex terminals will remain open."))
        {
            NoteSetup("COG update deferred. Reopen Installation Center to try again.");
            return;
        }
        await Task.Run(()=>InstallEngine.CheckInstaller(setup,release,lifetime.Token));
        if(closing)return;
        using var process=Process.Start(new ProcessStartInfo(setup){UseShellExecute=true})??throw new InvalidOperationException("Installer handoff failed.");
        Close();
    }
}
