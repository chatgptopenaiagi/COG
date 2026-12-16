using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Cog;

public partial class InstallationCenter
{
    async Task Change(Action<InstallIndex> edit,string message,bool refresh=false)
    {
        var id=Selected;
        await Run(async token=>
        {
            Discard();
            await Task.Run(()=>store.Change(edit),token);
            if(refresh)await Host.InstallationChanged([id]);
            await Scan([id],false,token);
            Say(message);
        });
    }
    async void PinClick(object sender,RoutedEventArgs e)
    {
        var id=Selected;
        string version=VersionText.Text.Trim();
        if(version=="")version=snapshot?.Tools.GetValueOrDefault(id)?.Version??"";
        if(version==""){Say("Enter the release version to pin.",true);return;}
        bool preview=AllowPreview.IsChecked==true;
        await Change(s=>s.Pins[id]=Tools.Version(version,preview),"Pinned "+id.Label()+" to "+version);
    }
    async void IgnoreClick(object sender,RoutedEventArgs e)
    {
        var id=Selected;
        string version=VersionText.Text.Trim();
        if(version=="")version=latest.GetValueOrDefault(id)?.Version??"";
        if(version==""){Say("Check for updates first or enter the version to ignore.",true);return;}
        bool preview=AllowPreview.IsChecked==true;
        await Change(s=>s.Ignored[id]=Tools.Version(version,preview),"Ignored "+version);
    }
    async void UnpinClick(object sender,RoutedEventArgs e)
    {
        var id=Selected;
        await Change(s=>{s.Pins.Remove(id);s.Ignored.Remove(id);},"Using the stable channel.");
    }
    async void NotifyClick(object sender,RoutedEventArgs e)
    {
        bool enabled=Notify.IsChecked==true;
        await Change(s=>s.NotifyUpdates=enabled,enabled?"Startup update checks enabled.":"Startup update checks disabled.");
    }
    void ReleaseClick(object sender,RoutedEventArgs e)
    {
        if(!latest.TryGetValue(Selected,out var release)){Say("Check for updates for the selected component first.");return;}
        Host.Link(release.Notes);
    }
    async void UpdatesClick(object sender,RoutedEventArgs e)
    {
        CustomPanel.Visibility=Visibility.Visible;
        await CheckUpdates(false);
        UpdatesText.BringIntoView();
    }
    public Task CheckUpdates(bool automatic)=>Run(async token=>
    {
        var selected=Selection;
        var source=(SourceKind)Channel.SelectedIndex;
        Discard();
        var state=await Task.Run(store.Load,token);
        var ids=state.Active.Keys.Concat(automatic?[]:selected).Append(ToolId.Cog).Distinct().ToList();
        if(!automatic)ids.AddRange(Tools.Standard.Where(s=>s!=ToolId.Npx));
        await Scan(ids,false,token);
        var tools=snapshot!.Tools;
        var found=new Dictionary<ToolId,PackageRelease>();
        var report=new StringBuilder();
        var changed=new List<ToolId>();
        var catalog=new ReleaseCatalog(transport);
        foreach(var id in ids.Distinct())
        {
            if(id is ToolId.Npx or ToolId.Cargo)continue;
            var current=tools[id];
            if(!current.Working && (automatic || !selected.Contains(id)))continue;
            Say("Checking "+id.Label()+" releases…");
            try
            {
                var channel=id==ToolId.Codex && state.Selected(id)?.Package==ReleaseCatalog.Cli?SourceKind.Npm:
                    id.PackageId()!=null && source==SourceKind.WinGet || id==ToolId.Codex?source:SourceKind.Native;
                string line=channel==SourceKind.Native?ReleaseCatalog.UpdateLine(id,current.Version):"";
                var item=await Task.Run(()=>catalog.Resolve(id,line,channel,false,token),token);
                bool newer=Tools.Newer(item.Version,current.Version);
                bool ignored=state.Ignored.GetValueOrDefault(id)==item.Version;
                bool pinned=state.Pins.ContainsKey(id);
                bool compatible=item.NodeRanges?.Any(range=>!Tools.Satisfies(tools[ToolId.Node].Version,range))!=true;
                if(newer && compatible && !ignored && !pinned)changed.Add(id);
                found[id]=item;
                report.AppendLine($"{current.Name}   {current.Version} → {item.Version}   •   {item.Source}   {item.Published:yyyy-MM-dd}");
                report.AppendLine($"  {(item.SizeKnown?EngineeringTable.Bytes(item.KnownBytes):"Size unavailable")}   •   "+
                    (ignored?"Ignored":pinned?"Pinned":!compatible?"Node.js change needed":newer?"Newer release • validate before use":current.Working?"Current or newer":"Not installed")+
                    (state.Selected(id)!=null?"   •   prior version retained on update":"")+
                    (item.Format is PackageFormat.WinGet or PackageFormat.Setup or PackageFormat.BuildTools?"   •   installer may require restart":"   •   no Windows restart"));
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex){report.AppendLine(id.Label()+"   •   "+SetupMessages.Describe(ex));}
        }
        latest.Clear();foreach(var pair in found)latest.Add(pair.Key,pair.Value);
        if(found.Count>0)await Task.Run(()=>store.Change(s=>
        {
            foreach(var pair in found)
            {
                if(changed.Contains(pair.Key))s.Available[pair.Key]=pair.Value.Version;
                else s.Available.Remove(pair.Key);
            }
        }),token);
        UpdatesText.Visibility=Visibility.Visible;
        UpdatesText.Text=report.ToString();RefreshVersion();
        Say(found.Count==0?"No update sources could be verified. Your local tools remain available.":
            changed.Count==0?"No actionable updates from responding sources.":$"Available updates   {string.Join(", ",changed.Select(i=>i.Label()))}",found.Count==0);
    });
    async void LocationClick(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFolderDialog{Title="Choose a local parent folder for new private versions"};
        if(dialog.ShowDialog(Host)!=true)return;
        string path=dialog.FolderName;
        await Change(s=>InstallStore.SwitchLocation(path,s),"Location saved for future installations. Existing files were kept.");
    }
    async void BrowseToolClick(object sender,RoutedEventArgs e)
    {
        var id=Selected;
        if(id==ToolId.Cog){Say("You are already using this copy of COG.");return;}
        var dialog=new OpenFileDialog{Title="Select "+id.Label(),Filter="Windows programs|*.exe;*.cmd;*.bat;*.ps1"};
        if(dialog.ShowDialog(Host)!=true)return;
        string path=dialog.FileName;
        if(!Host.Ask("Run a version check on this program and use it in COG if verified?\n\n"+path))return;
        await Run(async token=>
        {
            string hash=await Task.Run(()=>LauncherIdentity.Digest(path),token);
            var result=await Task.Run(()=>SetupInspection.Probe(id,path,Ownership.UserManaged,token),token);
            if(!result.Working){Say(result.Detail,true);return;}
            await Task.Run(()=>store.Change(s=>LauncherIdentity.ReviewFile(s,id,path,hash,true)),token);
            await Host.InstallationChanged([id]);
            await Scan([id],false,token);
            Say(id.Label()+" "+result.Version+" selected.");
        });
    }
    async void AutoClick(object sender,RoutedEventArgs e)
    {
        var id=Selected;
        await Change(s=>{s.Active.Remove(id);s.External.Remove(id);},"Automatic discovery enabled. Private versions were retained.",true);
    }
    async void ClearDownloadsClick(object sender,RoutedEventArgs e)
    {
        await Run(async token=>
        {
            Say("Checking saved packages. This can take a moment for large downloads.");
            var downloads=new DownloadCache(store);
            var review=await Task.Run(()=>downloads.Preview(token),token);
            if(review.Items.Length==0){Say("No completed packages are eligible for removal. Other files were left in place.");return;}
            if(!Host.Ask($"Remove {review.Items.Length} completed download(s) totalling {EngineeringTable.Bytes(review.Bytes)}?\n"+
                review.Folder+"\n\nCOG will keep installed versions, interrupted downloads and recovery records. "+
                "Repair or reinstallation may need to download these packages again."))
            {Say("Saved packages kept.");return;}
            Say("Rechecking each download before removal…");
            try
            {
                var cleared=await Task.Run(()=>downloads.Clear(review,token),token);
                Say($"Removed {cleared.Items.Length} downloaded package(s) • {EngineeringTable.Bytes(cleared.Bytes)}. "+
                    $"Other files kept   {cleared.Retained}.");
            }
            catch(OperationCanceledException){Say("Stopped. Already cleared downloads can be fetched again when needed.");}
        });
    }
    async void RestoreClick(object sender,RoutedEventArgs e)
    {
        if(PrivateVersions.SelectedItem is not InstallReceipt receipt){Say("Select a previous private version first.");return;}
        if(!Host.Ask("Verify and activate "+receipt+"?\nEarlier versions will remain available."))return;
        await Run(async token=>
        {
            await Task.Run(()=>new InstallEngine(store,transport).Restore(receipt.Key,token),token);
            await Host.InstallationChanged([receipt.Id]);
            await Scan([receipt.Id],false,token);
            Say("Restored and verified "+receipt);
        });
    }
    async void RemoveClick(object sender,RoutedEventArgs e)
    {
        if(PrivateVersions.SelectedItem is not InstallReceipt receipt){Say("Select a private version first.");return;}
        if(!Host.Ask("Permanently remove this COG-managed version?\n"+receipt+"\n"+receipt.Directory+
            "\nThe program files will be deleted. Reinstallation may require a download."))return;
        await Run(async token=>
        {
            await Task.Run(()=>new InstallEngine(store,transport).Remove(receipt.Key,token),token);
            await Host.InstallationChanged([receipt.Id]);
            await Scan([receipt.Id],false,token);
            Say("Private version removed.");
        });
    }
    async void RecoverClick(object sender,RoutedEventArgs e)
    {
        if(!Host.Ask("Recover the interrupted operation? COG rolls back pending changes or completes an already committed removal. Changed files are retained for review."))return;
        await Run(async token=>
        {
            string message=await Task.Run(()=>new InstallEngine(store,transport).Recover(),token);
            await Scan(Selection,false,token);Say(message);
        });
    }
    async void RestoreInventoryClick(object sender,RoutedEventArgs e)
    {
        if(!Host.Ask("Restore the previous COG installation inventory? A copy of the current inventory will be retained. No tools will be deleted."))return;
        await Run(async token=>
        {
            await Task.Run(store.RestoreInventory,token);
            await Host.InstallationChanged(Tools.Standard);
            await Scan(Selection,true,token);
            Say("Restored the earlier private inventory. Review verification results.");
        });
    }
    async void AddPathClick(object sender,RoutedEventArgs e)=>await EditPath(false);
    async void RemovePathClick(object sender,RoutedEventArgs e)=>await EditPath(true);
    Task EditPath(bool remove)=>Run(async token=>
    {
        var id=Selected;
        var change=await Task.Run(()=>UserPath.Preview(store.Load(),id,remove),token);
        if(!change.Changed){Say("Already on PATH. No change required.");return;}
        if(!Host.Ask((remove?"Remove only this COG-created user PATH entry?":"Append this folder to your user PATH for new terminals?")+
            "\n\n"+change.Directory+(change.Shadowed?"\nAn earlier program with this name will retain priority.":"")+
            "\nOther entries and their precedence will be preserved."))return;
        await Task.Run(()=>UserPath.Apply(store,change,token),token);
        await Scan([id],false,token);
        Say("Verified the changed PATH in a fresh process. Open a new terminal to use it.");
    });
    async void ExportClick(object sender,RoutedEventArgs e)
    {
        var dialog=new SaveFileDialog {FileName="COG-installation",Filter="JSON|*.json|HTML|*.html|CSV|*.csv|Text|*.txt"};
        if(dialog.ShowDialog(Host)!=true)return;
        string path=dialog.FileName;
        await Run(async token=>
        {
            var report=EngineeringTable.Installation(history,snapshot?.Tools.Values.AsEnumerable()??[]);
            await Task.Run(()=>LocalData.AtomicWrite(path,Encoding.UTF8.GetBytes(report.Render(Path.GetExtension(path)))),token);
            Say("Exported component status and installation history without local paths.");
        });
    }
}
