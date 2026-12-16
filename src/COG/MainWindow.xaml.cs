using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Activity=Cog.Activity;

namespace Cog;

public partial class MainWindow : Window
{
    private Settings settings=new();
    private readonly SettingsStore store=new(LocalData.Root);
    private readonly StartupHealth startup=new(LocalData.Root);
    private readonly ActivityLog log=new(LocalData.Root);
    private readonly DiagnosticHistory history=new(LocalData.Root);
    private readonly CapabilityEngine capabilityEngine=new(LocalData.Root);
    private readonly Readiness readiness=new();
    private readonly Dictionary<Instrument,InstrumentRow> instruments=[];
    private readonly CancellationTokenSource lifetime=new();
    private readonly DispatcherTimer monitor=new();
    private readonly DispatcherTimer previewTimer=new(){Interval=TimeSpan.FromMilliseconds(225)};
    private readonly DispatcherTimer browserTimer=new(){Interval=TimeSpan.FromMilliseconds(300)};
    private bool previousStartupFailed,configured,closing,filling,firstRun=true;
    private Installation? cli,shell;
    private CapabilitySet? caps;
    private List<Installation> cliChoices=[],shellChoices=[];
    private string? terminal,browser;
    private string unverifiedSettings="";
    private AuthStatus? auth;
    private int revision;
    private bool inMonitor;
    private static Visibility ShowIf(bool value)=>value?Visibility.Visible:Visibility.Collapsed;
    private Brush Paint(string name)=>(Brush)FindResource(name);

    public MainWindow()
    {
        InitializeComponent();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-24);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-24);
        try {settings=store.Load();}
        catch {unverifiedSettings="COG settings need attention. Using defaults in memory. Review Recovery before saving.";}
        RecipeChoice.ItemsSource=Enum.GetValues<RecoveryRecipe>();
        RecipeChoice.SelectedIndex=0;
        Navigation.SelectedIndex=0;
        ModelBox.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler(ModelEdited));
        ProfileBox.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler(OptionChanged));
        BrowserChoices.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler(BrowserEdited));
        Loaded+=async (_,_)=>{
            configured=true;
            LoadControls();
            StartSetup();
            try {previousStartupFailed=startup.Begin();Event(Activity.Started,"Checking local tools…");}
            catch {unverifiedSettings="COG profile is read-only. You can still open Codex.";}
            await Refresh(false);
        };
        readiness.Changed+=_=>RenderState();
        monitor.Tick+=async (_,_)=>{
            if(inMonitor || closing)return;
            inMonitor=true;
            try {await MonitorOnce();}
            finally { inMonitor=false; }
        };
        previewTimer.Tick+=async (_,_)=>{previewTimer.Stop();await Preview(false);};
        browserTimer.Tick+=async (_,_)=>{browserTimer.Stop();await BrowserSelection();};
        revealTimer.Tick+=(_,_)=>HideSecret();
        clipboardTimer.Tick+=(_,_)=>ClearClipboard();
        Deactivated+=(_,_)=>HideSecret();
        Closing+=(_,_)=>{
            closing=true;revision++;monitor.Stop();previewTimer.Stop();browserTimer.Stop();
            SetupPane.Stop();AdapterPane.Stop();DevelopmentPane.Stop();loadingScope?.Cancel();
            lifetime.Cancel();readiness.Dispose();login.Dispose();HideSecret();ClearClipboard();SecretInput.Clear();
            try{startup.Complete();}catch{}
        };
    }

    private void Event(Activity activity,string message)
    {
        if(closing)return;
        StatusBar.Text=message;
        try
        {
            log.Write(activity);
            history.Add(activity.ToString().StartsWith("Login")?DiagnosticCategory.Authentication:DiagnosticCategory.Application,
                activity==Activity.OperationFailed?DiagnosticOutcome.Failed:DiagnosticOutcome.Completed);
            UpdateHistory();
        }
        catch { StatusBar.Text+=" Diagnostic history is unavailable."; }
    }
    private void Error(string message)
    {
        if(closing)return;
        Event(Activity.OperationFailed,message);
        MessageBox.Show(this,message,"COG",MessageBoxButton.OK,MessageBoxImage.Warning);
    }
    private bool Confirm(string message)=>!closing && MessageBox.Show(this,message,"COG — confirm action",
        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    private void Copy(string text,string success)
    {
        if(string.IsNullOrEmpty(text))return;
        try {Clipboard.SetText(text);StatusBar.Text=success;}
        catch {StatusBar.Text="Clipboard unavailable. Try again.";}
    }

    private void LoadControls()
    {
        filling=true;
        try
        {
            WorkingPath.Text=settings.WorkingDirectory;
            ThemeChoice.IsChecked=settings.DarkTheme;
            ApplyTheme();
            if(settings.ExpertMode)Expert.IsChecked=true;else Simple.IsChecked=true;
            SetMode(settings.ExpertMode);
            MonitorChoice.IsChecked=settings.MonitorEnabled;
            PollBox.Text=settings.PollSeconds.ToString();
            FollowChoice.IsChecked=settings.FollowHome;
            CodexHomeBox.IsEnabled=!settings.FollowHome;
            CodexHomeBox.Text=settings.CodexHome;
            CodexPathBox.Text=settings.CodexPath;
            PowerShellPathBox.Text=settings.PowerShellPath;
            BrowserChoices.Text=settings.BrowserPath;
            ConfirmUngoogled.IsChecked=settings.UngoogledConfirmed;
            MxcChoice.IsChecked=settings.UseMxcSandbox;
            NoAlternate.IsChecked=settings.NoAlternateScreen;
            ProfileBox.Text=settings.CodexProfile;
            ModelBox.Text=settings.Model;
            ApplyMonitor();RefreshProjects();RefreshBackups();SetHosts();
            RenderState();
        }
        finally {filling=false;}
    }
    private void TabChanged(object sender,SelectionChangedEventArgs e)
    {
        int idx=Navigation.SelectedIndex;
        if(idx<0 || Pages==null)return;
        for(int i=0;i<Pages.Children.Count;i++)Pages.Children[i].Visibility=ShowIf(i==idx);
        PageTitle.Text=((ListBoxItem)Navigation.SelectedItem).Content.ToString();
        if(idx==6)PageTitle.Text="Universal Development Center";
        if(idx==15)PageTitle.Text="ACP Integration Center";
        PageScroll.ScrollToTop();
        if(!configured)return;
        HideSecret();SecretInput.Clear();
        if(idx==1)SchedulePreview();
        if(idx==2 || idx==4)_=RefreshProcesses();
        if(idx==3)RefreshProjects();
        if(idx==6)DevelopmentPane.Begin();
        if(idx==6 && infrastructure==null && readiness[Instrument.Infrastructure].State!=InstrumentState.DISCOVERING)_=CheckInfrastructure();
        if(idx==8 && readiness[Instrument.Guardian].State!=InstrumentState.DISCOVERING)_=CheckGuardian();
        if(idx==9)RefreshBackups();
        if(idx==10)LoadVault();
        if(idx==12)_=BrowserSelection();
        if(idx==13)try{UpdateHistory();}catch{StatusBar.Text="Local history unavailable.";}
        if(idx==14 && !requestingPlan)SetupPane.Begin(welcome);
        if(idx==15)AdapterPane.Refresh();
    }
    private void NavigateClick(object sender,RoutedEventArgs e)=>Navigation.SelectedIndex=int.Parse((string)((Button)sender).Tag);
    private void ModeChanged(object sender,RoutedEventArgs e)
    {
        if(!configured || filling)return;
        SetMode(sender==Expert);ApplyCapabilities(false);
    }
    private void SetMode(bool expert)
    {
        if(!expert && Navigation.SelectedIndex is >=7 and <12 or 13)Navigation.SelectedIndex=0;
        settings.ExpertMode=expert;
        for(int i=6;i<Navigation.Items.Count;i++)
            ((ListBoxItem)Navigation.Items[i]).Visibility=ShowIf(i is 6 or 12 or 14 or 15||expert);
        SetupPane.Mode(expert);DevelopmentPane.Mode(expert);LegacyInventory.Visibility=ShowIf(expert);
        ExpertTerminal.Visibility=ExpertSettings.Visibility=ShowIf(expert);
        ResetAccess();
    }
    private void ThemeChanged(object sender,RoutedEventArgs e)
    {
        if(!configured || filling)return;
        settings.DarkTheme=ThemeChoice.IsChecked==true;
        ApplyTheme(); RenderState();RenderInstruments();DevelopmentPane.ThemeChanged();
    }
    private void ApplyTheme()
    {
        (string Key,string Dark,string Light)[] colors=[
            ("Surface","#091321","#F1F5FA"),("Panel","#101F32","#FFFFFF"),("Rail","#0C1929","#F9FBFF"),
            ("ControlSurface","#182D44","#E5EEF9"),("Field","#0A1829","#FAFCFF"),("Line","#29405A","#C7D6E4"),
            ("Ink","#F3F8FC","#122941"),("Muted","#A9BED4","#4B637A"),("Accent","#52E6D0","#006F68"),
            ("OnAccent","#072830","#FFFFFF"),("Blue","#86B8FF","#225BA3"),("Warn","#FFD394","#8A4900"),
            ("Passed","#70E6AC","#146642"),("Failed","#FFA39F","#A21E22"),
            ("Active","#113943","#D9F3F0"),("Hover","#20384F","#E2ECF7")];
        foreach(var (key,dark,light) in colors)
            Application.Current.Resources[key]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.DarkTheme?dark:light));
    }

    private void RenderState()
    {
        if(!configured||closing)return;
        string? status=readiness[Instrument.Codex].State switch
        {
            InstrumentState.DISCOVERING=>"CHECKING CODEX",InstrumentState.NOT_CHECKED=>"STARTING",
            InstrumentState.CANCELLED=>"CHECK CANCELLED",_=>"CODEX NEEDS ATTENTION"
        };
        var launcher=LauncherCli;
        ReadyLabel.Text=launcher==null?status:boundLaunch!=null?"PROJECT CLI READY":"CODEX CLI READY";
        ReadyDot.Fill=new SolidColorBrush(launcher==null?Color.FromRgb(255,204,129):Color.FromRgb(82,230,208));
        FooterVersion.Text=launcher==null?"COG 3.0":"Codex CLI "+launcher.Version;
        object Item(Instrument key,string name,string? value)
        {
            var state=readiness[key].State;
            return new { Name=name,Value=value??(state switch
                {InstrumentState.NOT_CHECKED=>"Not checked",InstrumentState.DISCOVERING=>"Checking…",
                 InstrumentState.CANCELLED=>"Cancelled",InstrumentState.AUTH_REQUIRED=>"Sign in",_=>"Unavailable"}),
                Brush=Paint(state==InstrumentState.AVAILABLE || key==Instrument.Codex && launcher!=null ? "Accent" :
                state is InstrumentState.DISCOVERING or InstrumentState.NOT_CHECKED?"Muted":"Warn") };
        }
        HomeStatus.ItemsSource=new[]{Item(Instrument.Codex,"Codex CLI",launcher?.Version),Item(Instrument.PowerShell,"PowerShell",
            developmentScope?.Tools.FirstOrDefault(t=>t.Id=="powershell")?.Version??shell?.Version),
            Item(Instrument.Authentication,"Sign-in",auth?.State switch {AuthState.ChatGpt=>"ChatGPT",AuthState.ApiKey=>"API key",AuthState.Unauthenticated=>"Sign in",_=>null}),
            Item(Instrument.Browser,"Browser",browser==null?null:DeviceBrowserLabel.Text)};
        var selected=(StateList.SelectedItem as InstrumentStatus)?.Instrument;
        var states=readiness.Snapshot();
        StateList.ItemsSource=states;
        if(selected.HasValue) StateList.SelectedItem=states.First(e=>e.Instrument==selected);
        CancelCheck.Visibility=ShowIf(states.Any(s=>s.State==InstrumentState.DISCOVERING));
        DiscoveryText.Text=string.Join("\n",cliChoices.Concat(shellChoices));
        HomePathText.Text=AuthHome.Text=settings.CodexHome;
        if(cli==null)InstalledText.Text="No verified CLI";
        else InstalledText.Text=cli.Version+"   ·   "+cli.Channel;
        RenderUpdate();
    }
    private void LearnClick(object sender,RoutedEventArgs e)=>MessageBox.Show(this,
        "Pick a folder and choose Open Codex CLI. Review the launch settings, then confirm. Closing COG leaves your terminal open.\n\nUse Sessions to resume or fork a saved conversation. Sign in through Codex only. GitHub is optional.\n\nExpert mode includes tool checks, settings recovery, the Windows credential vault and detailed command previews. Save your choices in Settings.\n\nCOG is an independent companion and is not an OpenAI product.","Using COG",MessageBoxButton.OK,MessageBoxImage.Information);
}
