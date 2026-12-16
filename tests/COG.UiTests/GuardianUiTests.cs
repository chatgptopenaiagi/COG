using Cog;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Reflection;

internal static class GuardianUiTests
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr window,int id);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,uint message,IntPtr w,IntPtr l);
    static async Task Answer(bool yes)
    {
        for(int i=0;i<200;i++)
        {
            var dialog=FindWindow("#32770","COG — confirm action");
            if(dialog!=IntPtr.Zero)
            {
                GetWindowThreadProcessId(dialog,out uint pid);
                if(pid==Environment.ProcessId)
                {
                    SendMessage(GetDlgItem(dialog,yes?6:7),0xF5,IntPtr.Zero,IntPtr.Zero);
                    return;
                }
            }
            await Task.Delay(60);
        }
        throw new TimeoutException("Confirmation was not shown.");
    }
    static async Task Until(Func<bool> ready,int seconds=55)
    {
        var end=DateTime.UtcNow.AddSeconds(seconds);
        while(!ready()) { if(DateTime.UtcNow>end)throw new TimeoutException(); await Task.Delay(80); }
    }
    // Documentation render from this synthetic window only. No desktop capture.
    static void RenderExample(MainWindow window,string folder)
    {
        var picker=(TextBox)window.FindName("WorkingPath");
        var recent=(ListBox)window.FindName("HomeRecent");
        var empty=(FrameworkElement)window.FindName("EmptyRecent");
        var previous=recent.ItemsSource;
        var original=picker.Text;
        try
        {
            picker.Text=@"C:\Projects\Orion";
            picker.CaretIndex=0;
            recent.ItemsSource=new[]{"Orion","Atlas Reader","Field Notes"}.Select((name,i)=>new
                {Name=name,Directory=@"C:\Projects\"+name,When=DateTime.Today.AddDays(-i).ToString("MMM d")}).ToArray();
            empty.Visibility=Visibility.Collapsed;
            window.UpdateLayout();
            var surface=(FrameworkElement)window.Content;
            var image=new RenderTargetBitmap((int)surface.ActualWidth,(int)surface.ActualHeight,96,96,PixelFormats.Pbgra32);
            image.Render(surface);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
            Directory.CreateDirectory(folder);
            using var output=File.Create(Path.Combine(folder,"home.png"));png.Save(output);
        }
        finally{picker.Text=original;recent.ItemsSource=previous;empty.Visibility=Visibility.Visible;}
    }
    public static async Task Run(string root,string shell,Action<string,bool> check)
    {
        string profile=Path.Combine(root,"guardian-ui-profile");
        LocalData.SelectProfile(profile);
        LocalData.SecureDirectory(profile);
        var store=new SettingsStore(profile);
        string home=Directory.CreateDirectory(Path.Combine(root,"guardian-ui-home")).FullName;
        string folder=Directory.CreateDirectory(Path.Combine(root,"Orion Zürich 空")).FullName;
        string configuration=Path.Combine(home,"config.toml");
        File.WriteAllText(configuration,"[tui.model_availability_nux]\n\"synthetic-model\" = 1\n");
        File.WriteAllText(Path.Combine(home,"test.config.toml"),"# synthetic profile\n");
        // Missing schema is a legacy v2 profile. Never point to the active CLI home.
        File.WriteAllText(store.FilePath,JsonSerializer.Serialize(new{CodexHome=home,WorkingDirectory=folder,
            PowerShellPath=shell,PollSeconds=90,ExpertMode=false,DarkTheme=true}));
        var fingerprint=store.Fingerprint;
        var window=new MainWindow {Title="COG test • disposable app profile", ShowActivated=false, IsHitTestVisible=false};
        T Find<T>(string name) where T:class => (T)window.FindName(name);
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        void Invoke(string method) => typeof(MainWindow).GetMethod(method,flags)!.Invoke(window,[window,new RoutedEventArgs()]);
        async Task Confirm(string method,bool yes)
        {
            var answer=Task.Run(()=>Answer(yes)); Invoke(method); await answer;
        }
        ListBox Nav()=>Find<ListBox>("Navigation");
        Readiness States()=>(Readiness)typeof(MainWindow).GetField("readiness",flags)!.GetValue(window)!;
        bool Done()=>!States().Snapshot().Any(s=>s.State==InstrumentState.DISCOVERING);
        bool Visible(string name)=>Find<FrameworkElement>(name).Visibility==Visibility.Visible;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
        int beats=0;
        timer.Tick+=(_,_)=>beats++;
        try
        {
            timer.Start(); window.Show();
            check("Simple mode exposes the launch button immediately",Find<Button>("TerminalButton").IsEnabled && !Visible("ExpertTerminal"));
            check("Seven simple destinations and fourteen total destinations",Nav().Items.Count==14 && Nav().Items.Cast<ListBoxItem>().Count(i=>i.Visibility==Visibility.Visible)==7);
            await Until(()=>Find<TextBlock>("CheckedText").Text.StartsWith("Checked ") && Done());
            check("WPF dispatcher ticks throughout instrument discovery",beats>=5);
            check("Migrating a legacy COG profile did not rewrite settings at startup",store.Fingerprint==fingerprint && store.Load().SchemaVersion==3);
            check("Four independent home indicators",Find<ItemsControl>("HomeStatus").Items.Count==4 && Find<TextBlock>("ReadyLabel").Text=="CODEX CLI READY");
            check("PowerShell and CLI paths validated",Find<TextBox>("PowerShellPathBox").Text==shell && File.Exists(Find<TextBox>("CodexPathBox").Text));
            check("Unauthenticated home leaves interactive launch enabled",States()[Instrument.Authentication].State==InstrumentState.AUTH_REQUIRED && Find<Button>("TerminalButton").IsEnabled);
            check("Official session controls available",Find<Button>("HomeResume").IsEnabled && Find<Button>("ForkButton").IsEnabled && Find<Button>("RefreshSessions").IsEnabled);
            check("No automatic monitoring on a legacy profile",Find<CheckBox>("MonitorChoice").IsChecked!=true);
            if(Environment.GetEnvironmentVariable("COG_SAMPLE_VIEW") is {Length:>0} sample)RenderExample(window,sample);
            Find<RadioButton>("Expert").IsChecked=true; Nav().SelectedIndex=1;
            check("Expert mode includes launch settings and diagnostics",Visible("ExpertTerminal") && Nav().Items.Cast<ListBoxItem>().All(i=>i.Visibility==Visibility.Visible));
            check("No initial permission bypass",Find<CheckBox>("Bypass").IsChecked!=true && (string)Find<ComboBox>("ApprovalChoice").SelectedItem=="on-request");
            Find<CheckBox>("Bypass").IsChecked=true;
            check("Incompatible access selectors disabled together",!Find<ComboBox>("SandboxChoice").IsEnabled && !Find<ComboBox>("ApprovalChoice").IsEnabled);
            Find<RadioButton>("Simple").IsChecked=true; Find<RadioButton>("Expert").IsChecked=true;
            check("Mode changes discard elevated selections and preserve the project",Find<CheckBox>("Bypass").IsChecked!=true && Find<TextBox>("WorkingPath").Text==folder);
            var model=Find<ComboBox>("ModelBox"); model.SelectedIndex=0;
            await Until(()=>Find<ComboBox>("EffortChoice").IsEnabled);
            Find<ComboBox>("EffortChoice").SelectedIndex=1;
            var config=Find<ComboBox>("ProfileBox");
            check("Profile selection enumerates documented file names",config.Items.Contains("test"));
            config.Text="test";
            Find<CheckBox>("NoAlternate").IsChecked=true;
            Invoke("PreviewTerminalClick");
            await Until(()=>Find<TextBox>("TerminalPreview").Text.Contains("model_reasoning_effort="));
            string command=Find<TextBox>("TerminalPreview").Text;
            check("Exact preview includes home, model, effort, profile and scrollback",new[]{home,folder,model.Text,"--profile","--no-alt-screen","workspace-write"}.All(command.Contains));
            config.Text="";model.Text="";Find<CheckBox>("NoAlternate").IsChecked=false;
            Nav().SelectedIndex=3; Invoke("FavoriteClick");
            await Until(()=>Find<ListBox>("Favorites").Items.Count==1);
            check("Encrypted favorite survives a separate history read",new ProjectHistory(profile).Read().Single().Directory==folder);
            Nav().SelectedIndex=2;
            await Confirm("ResumeClick",false);
            await Confirm("ForkClick",false);
            check("Declined resume and fork leave the project unopened",new ProjectHistory(profile).Read().Single().Opened==null);
            Nav().SelectedIndex=12;
            var theme=Find<CheckBox>("ThemeChoice");
            Color Surface()=>((SolidColorBrush)Application.Current.Resources["Surface"]).Color;
            check("Navy theme is active",Surface()==(Color)ColorConverter.ConvertFromString("#091321"));
            theme.IsChecked=false;
            check("Light palette is applied live",Surface()==(Color)ColorConverter.ConvertFromString("#F1F5FA"));
            var browsers=Find<ComboBox>("BrowserChoices");
            var edge=browsers.Text;
            var chrome=browsers.Items.Cast<string>().FirstOrDefault(p=>Browser.Identify(p)==BrowserKind.Chrome);
            if(chrome!=null)
            {
                browsers.Text=chrome;
                await Until(()=>Find<TextBlock>("BrowserName").Text=="Google Chrome");
                check("Chrome can never be confirmed as Ungoogled Chromium",!Visible("ConfirmUngoogled"));
                browsers.Text=edge;
            }
            Nav().SelectedIndex=8;
            var findings=Find<ListBox>("FindingsList");
            await Until(()=>findings.Items.Count>=15 && Done());
            check("Guardian offers sign-in recovery for the isolated signed-out home",findings.Items.OfType<HealthFinding>().Any(f=>f.Recovery==RecoveryRecipe.CodexLogin));
            File.WriteAllText(configuration,"[tui.model_availability_nux]\n\"synthetic-model\" = 3\n");
            Invoke("GuardianClick");
            await Until(()=>findings.Items.OfType<HealthFinding>().Any(f=>f.Check==HealthCheck.ConfigurationChanged && f.Status==HealthStatus.Changed));
            var changed=findings.Items.OfType<HealthFinding>().Single(f=>f.Check==HealthCheck.ConfigurationChanged);
            check("Configuration drift prompts a review without automatic repair",changed.Recovery==null && changed.Explanation.Contains("No repair is required") && File.ReadAllText(configuration).Contains("= 3"));
            var safe=(string)typeof(MainWindow).GetMethod("SafeReport",flags)!.Invoke(window,null)!;
            using var doc=JsonDocument.Parse(safe);
            check("Diagnostic export is structured and path free",!safe.Contains("guardian-ui-home") && !safe.Contains("Zürich") && !safe.Contains("synthetic-model") && doc.RootElement.GetProperty("checks").GetArrayLength()>=15);
            check("Diagnostic history includes timestamp and outcome",doc.RootElement.GetProperty("events")[0].TryGetProperty("Timestamp",out _) && doc.RootElement.GetProperty("events")[0].TryGetProperty("Outcome",out _));
            Nav().SelectedIndex=9;
            Find<ComboBox>("RecipeChoice").SelectedItem=RecoveryRecipe.PowerShellSelection;
            Invoke("PrepareRecoveryClick");
            await Until(()=>Find<Button>("ApplyRecoveryButton").IsEnabled);
            check("Recovery preview shows the verified executable",Find<TextBox>("RecoveryPreview").Text.Contains(shell));
            await Confirm("ApplyRecoveryClick",false);
            check("Declining recovery leaves saved settings unchanged",store.Fingerprint==fingerprint);
            await Confirm("ApplyRecoveryClick",true);
            await Until(()=>Find<TextBlock>("StatusBar").Text.StartsWith("Recovered:") && Done());
            check("Authorized repair verifies and backs up COG preferences",store.Backups().Count==1 && store.Verify(store.Backups()[0]) && !store.Load().DarkTheme);
            Find<ComboBox>("BackupChoice").SelectedIndex=0;
            await Until(()=>Find<Button>("RestoreButton").IsEnabled);
            var changes=Find<ListBox>("ChangesList");
            changes.SelectedItems.Add(changes.Items.OfType<SettingChange>().Single(x=>x.Name==nameof(Settings.DarkTheme)));
            await Confirm("RestoreSettingsClick",true);
            await Until(()=>Find<TextBlock>("StatusBar").Text=="Selected preferences restored." && Done());
            check("Selective theme restore retains expert mode and new launcher selection",store.Load().DarkTheme && store.Load().ExpertMode && File.Exists(store.Load().CodexPath));
            Nav().SelectedIndex=13;
            Invoke("RefreshClick");
            await Until(()=>States()[Instrument.Codex].State==InstrumentState.DISCOVERING);
            Invoke("CancelChecks");
            await Until(Done);
            check("Cancel is observable and leaves the launch path enabled",States().Snapshot().Any(s=>s.State==InstrumentState.CANCELLED) && Find<Button>("TerminalButton").IsEnabled);
            var state=Find<ListBox>("StateList");
            state.SelectedItem=state.Items.OfType<InstrumentStatus>().Single(s=>s.Instrument==Instrument.Codex);
            Invoke("RetryClick");
            await Until(()=>States()[Instrument.Codex].State==InstrumentState.AVAILABLE && Done());
            check("Codex-only retry completes independently",States()[Instrument.Capabilities].State==InstrumentState.AVAILABLE);
            window.Width=870;window.Height=610;window.UpdateLayout();
            check("Compact window retains navigation and scrolling",Nav().ActualHeight>100 && Find<ScrollViewer>("PageScroll").ScrollableHeight>0);
            check("Project and mode controls have keyboard access",AutomationProperties.GetName(Find<TextBox>("WorkingPath"))=="Project folder" && Find<RadioButton>("Expert").Focusable);
        }
        finally {timer.Stop();window.Close();}
        check("Clean window exit removes only the COG startup marker",!File.Exists(Path.Combine(profile,"session.running")));
    }
}
