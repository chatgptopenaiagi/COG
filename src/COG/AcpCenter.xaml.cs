using Microsoft.Win32;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Cog;

public partial class AcpCenter : UserControl
{
    readonly InstallStore store=new();
    MainWindow Host=>(MainWindow)Window.GetWindow(this);
    AcpEndpoint? endpoint,verified;
    string? custom;
    string? original;
    CancellationTokenSource? active;
    public AcpCenter()=>InitializeComponent();
    public void Stop()=>active?.Cancel();
    async Task Work(Func<CancellationToken,Task> action)
    {
        if(active!=null)return;
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(Host.ClosingToken);
        active=limit;
        TestAcp.IsEnabled=false;StopTest.Visibility=Visibility.Visible;
        try{await action(limit.Token);}
        catch(Exception ex){verified=null;Result.Text=SetupMessages.Describe(ex);}
        finally
        {
            active=null;StopTest.Visibility=Visibility.Collapsed;
            TestAcp.IsEnabled=endpoint!=null;ShowClient();
        }
    }
    public void Refresh()=>_=Work(Discover);
    async Task Discover(CancellationToken token)
    {
        AdapterStatus.Text="Looking for Codex ACP…";
        var data=await Task.Run(()=>
        {
            var index=store.Load();
            var receipt=index.Selected(ToolId.Acp);
            var file=LauncherIdentity.Known(ToolId.Acp);
            var node=Discovery.NodePath();
            return (index,receipt,file,node,clients:AcpClients.Discover());
        },token);
        token.ThrowIfCancellationRequested();
        Clients.ItemsSource=data.clients;
        if(data.clients.Length>0)Clients.SelectedIndex=0;
        original=data.receipt?.ExternalCodex;
        custom=data.index.AcpCodex;
        endpoint=data.file==null?null:new(data.file,data.node,custom??original);
        verified=null;
        if(custom!=null)Dependency.SelectedIndex=2;
        else Dependency.SelectedIndex=0;
        Explain();
        AdapterPath.Text=data.file??"Use Installation Center to add the adapter and its runtime.";
        if(endpoint==null){AdapterStatus.Text="No ACP adapter found";return;}
        AdapterStatus.Text="Checking the adapter…";
        var current=endpoint;
        try
        {
            string version=await Task.Run(()=>AcpProtocol.Version(current,token),token);
            AdapterStatus.Text="Codex ACP "+version+"   •   "+(data.receipt==null?"External installation":"COG managed")+
                (data.receipt?.BundledCodex is {} cli?"   •   Includes Codex "+cli:"");
        }
        catch{AdapterStatus.Text="Adapter unavailable. Verify Node.js and the selected package.";throw;}
    }
    void Explain()
    {
        if(DependencyText==null)return;
        string? value=Dependency.SelectedIndex switch{1=>Host.SetupSettings().CodexPath,2=>custom,_=>original};
        DependencyText.Text=string.IsNullOrEmpty(value)?"The adapter resolves its own Codex package.":"Process-only CODEX_PATH   "+value;
        if(endpoint!=null)endpoint=endpoint with {Codex=value};
    }
    static string? Select(Window owner,string label,string filter)
    {
        var dialog=new OpenFileDialog{Title=label,Filter=filter};
        return dialog.ShowDialog(owner)==true?dialog.FileName:null;
    }
    void DependencyChanged(object sender,SelectionChangedEventArgs e)
    {
        if(DependencyText==null || !IsLoaded)return;
        if(Dependency.SelectedIndex==2 && active==null)
        {
            custom=Select(Host,"Choose an official Codex launcher","Codex|*.exe;*.cmd");
            if(custom==null){Dependency.SelectedIndex=0;return;}
        }
        verified=null;Explain();ShowClient();
    }
    async void BrowseClick(object sender,RoutedEventArgs e)
    {
        string? file=Select(Host,"Choose Codex ACP","Adapter|*.cmd;*.exe;*.js;*.mjs;*.cjs;*.ps1");
        if(file==null || !Host.Ask("Run a version check and select this adapter?\n\n"+file))return;
        await Work(async token=>
        {
            await Task.Run(async ()=>
            {
                string hash=LauncherIdentity.Digest(file);
                _=await AcpProtocol.Version(new(file,Discovery.NodePath(),null),token);
                store.Change(s=>LauncherIdentity.ReviewFile(s,ToolId.Acp,file,hash,true));
            },token);
            await Discover(token);
        });
    }
    async void TestClick(object sender,RoutedEventArgs e)
    {
        Explain();
        if(endpoint is not {} request)return;
        if(Dependency.SelectedIndex>0 && string.IsNullOrEmpty(request.Codex)){Result.Text="Select a working Codex CLI first.";return;}
        if(Dependency.SelectedIndex==2 && !Host.Ask("Test this Codex program with the selected adapter?\n\n"+request.Codex))return;
        int protocol=Protocol.SelectedIndex+1;
        await Work(async token=>
        {
            verified=null;
            Result.Text="Starting a private adapter and Codex App Server for initialization…";
            var result=await Task.Run(()=>AcpProtocol.Test(request,token,protocol),token);
            if(request!=endpoint)return;
            verified=request;
            Result.Text=result.Summary;
            var value=Dependency.SelectedIndex==0?null:request.Codex;
            await Task.Run(()=>{if(store.Load().AcpCodex!=value)store.Change(s=>s.AcpCodex=value);},token);
        });
    }
    void ShowClient()
    {
        if(Clients.SelectedItem is not ClientInstallation item)
        {
            ClientInfo.Text="No supported local IDE was detected. The adapter can still be tested independently.";
            OpenClient.IsEnabled=ConfigureClient.IsEnabled=UndoClient.IsEnabled=false;return;
        }
        ClientInfo.Text=item.Support+"\n"+item.File+(item.Config!=""?"\n"+item.Config:"")+
            (verified==null && item.Config!=""?"\nTest the adapter before configuring an editor.":"");
        OpenClient.IsEnabled=true;UndoClient.IsEnabled=item.Config!="";
        ConfigureClient.IsEnabled=item.Config!="" && verified!=null && verified==endpoint;
    }
    void ClientChanged(object sender,SelectionChangedEventArgs e)=>ShowClient();
    async void ConfigureClick(object sender,RoutedEventArgs e)
    {
        if(Clients.SelectedItem is not ClientInstallation item || verified is not {} selected || selected!=endpoint)return;
        await Work(async token=>
        {
            var preview=await Task.Run(()=>AcpClients.Preview(item,selected),token);
            if(preview.Inserted==""){Result.Text=preview.Description;return;}
            if(!Host.Ask(preview.Description+"\nApply this configuration?"))return;
            await Task.Run(()=>AcpClients.Apply(preview),token);
            await Discover(token);Result.Text="Configuration written. Open the IDE to verify its client connection.";
        });
    }
    async void UndoClick(object sender,RoutedEventArgs e)
    {
        if(Clients.SelectedItem is not ClientInstallation item || !Host.Ask("Remove only the unchanged agent entry created by COG?\n"+item.Config))return;
        await Work(async token=>{await Task.Run(()=>AcpClients.Restore(item),token);await Discover(token);Result.Text="Restored the prior agent configuration.";});
    }
    async void OpenClick(object sender,RoutedEventArgs e)
    {
        if(Clients.SelectedItem is not ClientInstallation item || !Host.Ask("Open this development environment?\n\n"+item.File))return;
        await Work(token=>Task.Run(()=>Process.Start(new ProcessStartInfo(item.File){UseShellExecute=true})?.Dispose(),token));
    }
    void InstallClick(object sender,RoutedEventArgs e)=>Host.RequestSetup(new([ToolId.Acp]));
    void CenterClick(object sender,RoutedEventArgs e)=>Host.Visit(14);
    void RefreshClick(object sender,RoutedEventArgs e)=>Refresh();
    void CancelClick(object sender,RoutedEventArgs e)=>Stop();
}
