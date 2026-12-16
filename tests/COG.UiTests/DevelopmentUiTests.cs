using Cog;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static partial class GuardianUiTests
{
    static void RenderCurrent(MainWindow window,string? directory,string name)
    {
        if(string.IsNullOrEmpty(directory))return;
        window.UpdateLayout();
        var surface=(FrameworkElement)window.Content;
        var image=new RenderTargetBitmap((int)surface.ActualWidth,(int)surface.ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render(surface);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory(directory);
        using var output=File.Create(Path.Combine(directory,name+".png"));png.Save(output);
    }

    static async Task DevelopmentChecks(MainWindow window,string profile,string folder,Func<int> ticks,Action<string,bool> check)
    {
        string? sample=Environment.GetEnvironmentVariable("COG_SAMPLE_VIEW");
        T Main<T>(string name) where T:class=>(T)window.FindName(name);
        var dev=Main<DevelopmentCenter>("DevelopmentPane");
        T Control<T>(string name) where T:class=>(T)dev.FindName(name);
        void Click(string name)=>Control<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var nav=Main<ListBox>("Navigation");
        var registry=new DevelopmentRegistry(profile);
        string previous=Main<TextBox>("WorkingPath").Text;
        int started=ticks();
        nav.SelectedIndex=6;
        await Until(()=>!dev.Busy && File.Exists(registry.Inventory),100);
        var snapshot=registry.Load();
        check("Automatic tool scan uses a responsive window without the private reference registry",
            ticks()-started>=4 && snapshot.Instruments.Count>0 && Control<TextBlock>("RegisteredCount").Text==snapshot.Instruments.Count.ToString("N0"));
        dev.ShowTab(1);
        Control<ComboBox>("ScanKind").SelectedIndex=2;
        Click("RunDiscovery");
        check("Background advanced scan leaves the native launcher enabled",dev.Busy && Main<Button>("TerminalButton").IsEnabled);
        Click("StopScan");
        await Until(()=>!dev.Busy);
        check("Cancelled scan retains the previous completed inventory",registry.Load().Revision==snapshot.Revision &&
            Control<TextBlock>("ScanStatus").Text.Contains("Cancelled"));
        var node=snapshot.Select("node");
        if(node is not {ActiveAllowed:true})throw new InvalidOperationException("The workstation UI test requires a reviewed Node.js installation.");
        Control<ComboBox>("StateFilter").SelectedIndex=3;
        Control<TextBox>("SearchTools").Text=node.Path;
        var records=Control<ListBox>("Records");
        check("Filter selects a verified Node.js executable",records.Items.Count==1 && Control<TextBox>("Details").Text.Contains(node.Path));
        Control<ComboBox>("LabScope").SelectedIndex=1;
        Click("Identify");
        check("A review is required before execution",Control<Border>("PlanBox").IsVisible &&
            Control<TextBox>("ActionPreview").Text.Contains(node.Path) && !dev.Busy);
        Click("ReviewAccept");
        await Until(()=>!dev.Busy);
        var verified=registry.Load();
        var evidence=verified.Evidence.Single(e=>e.ToolId=="node");
        check("Lab verifies the selected runtime through the GUI",
            evidence is {Condition:ToolCondition.Verified,Level:VerificationLevel.Runtime} &&
            Control<TextBox>("Results").Text.Contains("Verified") && Control<TextBlock>("VerifiedCount").Text=="1");
        await Task.Delay(180);
        RenderCurrent(window,sample,"laboratory");
        dev.ShowTab(1);
        Click("SelectTools");
        await Until(()=>!dev.Busy && Control<TextBox>("ActivationText").Text.Contains(node.Path));
        await Until(()=>Main<TextBox>("TerminalPreview").Text.Contains("$p.Environment['PATH']"));
        check("Child PATH in the launch preview reflects the verified runtime",
            Main<TextBox>("TerminalPreview").Text.Contains(Path.GetDirectoryName(node.Path)!));
        string marker=Path.Combine(folder,"package.json");
        const string fixture="""{"engines":{"node":">=20"},"scripts":{"prepare":"echo forbidden>unexpected.txt"}}""";
        File.WriteAllText(marker,fixture);
        dev.ShowTab(2);
        Click("ReadProject");
        await Until(()=>!dev.Busy);
        check("Project review reads manifest dependencies without executing scripts",
            Control<TextBox>("ProjectText").Text.Contains("JavaScript") && File.ReadAllText(marker)==fixture &&
            !File.Exists(Path.Combine(folder,"unexpected.txt")));
        Main<RadioButton>("Simple").IsChecked=true;
        dev.ShowTab(0);
        check("Per-goal readiness is visible in Simple mode",Control<ItemsControl>("GoalReadinessRows").IsVisible &&
            Control<ItemsControl>("GoalReadinessRows").Items.Count>=EnvironmentRecipe.BuiltIns.Count);
        await Task.Delay(180);
        RenderCurrent(window,sample,"development");
        check("Switching mode retains the active project, evidence and tool selection",previous==Main<TextBox>("WorkingPath").Text &&
            registry.Load().Evidence.Count==verified.Evidence.Count && Control<TextBox>("ActivationText").Text.Contains(node.Path));
        dev.ShowTab(6);
        var export=DevelopmentReports.Create(verified,[verified.Find(node.Key)!],null,true,[]);
        string pdf=Path.Combine(profile,"capabilities.pdf");
        await Task.Run(()=>ReportPages.Pdf(export,pdf,default));
        string content=Encoding.ASCII.GetString(File.ReadAllBytes(pdf));
        check("Public PDF is the default and contains no selected installation or project folder",
            Control<ComboBox>("ReportKind").SelectedIndex==0 && content.StartsWith("%PDF-1.6") &&
            !content.Contains(folder) && !content.Contains(Path.GetDirectoryName(node.Path)!) && content.Contains("%%EOF"));
        nav.SelectedIndex=14;
        var setup=Main<InstallationCenter>("SetupPane");
        await Until(()=>!setup.Busy,90);
        check("Installation Center remains accessible after development verification",
            ((Button)setup.FindName("CompleteSetup")).IsEnabled && ((ListBox)setup.FindName("Overview")).Items.Count>0);
        await Task.Delay(180);
        RenderCurrent(window,sample,"installation");
        Main<RadioButton>("Expert").IsChecked=true;
        nav.SelectedIndex=6;dev.ShowTab(0);
    }
}
