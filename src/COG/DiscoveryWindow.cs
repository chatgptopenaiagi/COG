using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Cog;

public partial class MainWindow
{
    private Task Check<T>(Instrument key, int seconds, Func<CancellationToken,Task<T>> work,
        Func<T,(InstrumentState,string)> apply) =>
        readiness.Run(key,TimeSpan.FromSeconds(seconds),work,apply,lifetime.Token);
    private async Task Refresh(bool force)
    {
        if(closing)return;
        int sequence=++revision;
        StatusBar.Text="Checking local instruments…";
        monitor.Stop();
        var packages=Task.Run(()=>Discovery.Packages(lifetime.Token));
        var tasks=new List<Task>{CheckCli(force,sequence,packages),CheckShell(packages),CheckTerminal(packages),CheckBrowser(),CheckHome()};
        tasks.AddRange(new[]{Instrument.Git,Instrument.GitHub,Instrument.Node,Instrument.Npm}.Select(CheckUtility));
        if(Navigation.SelectedIndex==6)tasks.Add(CheckInfrastructure());
        await Task.WhenAll(tasks);
        if(sequence!=revision || closing)return;
        firstRun=false;
        CheckedText.Text="Checked "+DateTime.Now.ToString("HH:mm");
        Event(Activity.Refreshed,unverifiedSettings!=""?unverifiedSettings:cli==null
            ?Navigation.SelectedIndex==14?"Choose a setup option or continue without installing.":"Codex CLI is unavailable. Open Installation Center or retry."
            :"Local checks complete. You can open Codex.");
        ApplyMonitor();
        if(Navigation.SelectedIndex==8 || settings.MonitorEnabled) await CheckGuardian();
    }
    private Task CheckUtility(Instrument key)
    {
        return Check(key,8,async token=>
        {
            (string name,string? path)=key switch
            {
                Instrument.Git=>("Git",LauncherIdentity.Known(ToolId.Git)),
                Instrument.GitHub=>("GitHub CLI",LauncherIdentity.Known(ToolId.GitHub)),
                Instrument.Node=>("Node.js",Discovery.NodePath()),
                Instrument.Npm=>("NPM",Discovery.NpmPath()),
                _=>throw new ArgumentException()
            };
            return await Infrastructure.Probe(name,path,token,"--version");
        },r=>{instruments[key]=r;RenderInstruments();return (r.State,r.Version=="—"?r.Limitation:r.Version);});
    }
    private Task CheckHome()
    {
        var home=settings.CodexHome;
        return Check(Instrument.CodexHome,5,token=>Task.FromResult((Exists:Directory.Exists(home),Items:CodexDirectory.Inspect(home),
            Profiles:Directory.Exists(home)?Directory.EnumerateFiles(home,"*.config.toml",SearchOption.TopDirectoryOnly).Take(100)
                .Select(p=>Path.GetFileName(p)[..^12]).Where(n=>LaunchPlan.Identifier(n)).ToArray():[])),result=>
        {
            HomeContents.ItemsSource=result.Items;
            string current=ProfileBox.Text;
            ProfileBox.ItemsSource=result.Profiles;
            ProfileBox.Text=current;
            return result.Exists?(InstrumentState.AVAILABLE,"Home directory present"):(InstrumentState.UNAVAILABLE,"Home is absent or inaccessible");
        });
    }
    private InstrumentRow[] systemTools=[];
    private Task CheckTerminal(Task<string[]>? packages=null)
    {
        return Check(Instrument.Terminal,8,async token=>
        {
            var wt=Discovery.TerminalPath();
            var rows=Discovery.SystemTools(await (packages??Discovery.Packages(token)),wt);
            return (Wt:wt,Cmd:File.Exists(Processes.CommandPrompt),Rows:rows);
        },t=>
        {
            systemTools=t.Rows;terminal=t.Wt;SetHosts();RenderInstruments();
            return (t.Wt!=null||t.Cmd?InstrumentState.AVAILABLE:InstrumentState.UNAVAILABLE,
                t.Wt!=null?(Discovery.IsAlias(t.Wt)?"Windows Terminal alias":"Windows Terminal executable")+" and system console":
                    t.Cmd?"Command Prompt and system console":"Automatic console");
        });
    }
    private Task CheckShell(Task<string[]>? packages=null)
    {
        string path=settings.PowerShellPath;
        return Check(Instrument.PowerShell,20,token=>Discovery.PowerShell(path,token,packages),result=>
        {
            shellChoices=result;
            shell=result.FirstOrDefault(x=>x.Eligible);
            settings.PowerShellPath=shell?.Path??"";
            if(PowerShellPathBox.Text==path||PowerShellPathBox.Text.Length==0) PowerShellPathBox.Text=settings.PowerShellPath;
            SetHosts();RenderInstruments();
            MxcChoice.IsEnabled=InspectPermission.IsEnabled=caps?.Has("sandbox probe")==true;
            return shell!=null?(InstrumentState.AVAILABLE,shell.Version+" • "+(shell.Alias.Length>0?"resolved Windows alias":"executable"))
                :(InstrumentState.UNAVAILABLE,"PowerShell 7 missing. Use Automatic where available.");
        });
    }
    private Task CheckBrowser()
    {
        var saved=settings.BrowserPath;
        return Check(Instrument.Browser,7,token=>{
            var paths=Discovery.Browsers();var primary=Browser.Supported(saved)?saved:paths.FirstOrDefault();
            var system=Browser.DefaultHttps();
            var label=primary==null?"Use another device":Browser.Label(Browser.Identify(primary,saved==primary && settings.UngoogledConfirmed));
            return Task.FromResult((Paths:paths,Selected:primary,Default:system,HasDefault:Discovery.ValidFile(system),Label:label));
        },result=>
        {
            browser=result.Selected;
            bool changed=BrowserChoices.Text!=saved && BrowserChoices.Text.Length>0;
            string typed=BrowserChoices.Text;
            BrowserChoices.ItemsSource=result.Paths;
            settings.BrowserPath=browser??"";
            if(saved!=browser)settings.UngoogledConfirmed=false;
            BrowserChoices.Text=changed?typed:settings.BrowserPath;
            DefaultBrowserText.Text="Windows HTTPS default   "+(result.Default==""?"Unavailable":result.Default);
            DeviceBrowserLabel.Text=result.Label;
            hasDefaultBrowser=result.HasDefault;
            ConfigureAuth();
            return browser==null?(InstrumentState.UNAVAILABLE,"Device sign-in can use another device."):
                (InstrumentState.AVAILABLE,DeviceBrowserLabel.Text);
        });
    }
    private Task CheckCli(bool force,int generation,Task<string[]>? packages=null)
    {
        var copy=settings.Snapshot();
        var previous=cli;
        Task? detail=null;
        async Task Run()
        {
            await Check(Instrument.Codex,26,async token=>
            {
                var installs=await Discovery.Codex(copy,token,(winner,help)=>{
                    Dispatcher.Invoke(()=>
                    {
                        if(closing || revision!=generation || token.IsCancellationRequested)return;
                        detail=Adopt(winner,help,force,previous);
                    });
                },packages);
                return installs;
            },list=>
            {
                cliChoices=list;
                var verified=list.FirstOrDefault(i=>i.Eligible);
                if(verified!=null)
                {
                    if(cli?.Path==verified.Path)cli=verified;
                    return (InstrumentState.AVAILABLE,verified.Version+" • "+verified.Channel+" • version and help verified");
                }
                cli=null;caps=null;auth=null;readiness.Cancel(Instrument.Capabilities);readiness.Cancel(Instrument.Authentication);
                ApplyCapabilities(false);RenderInstruments();
                return (InstrumentState.UNAVAILABLE,"No working Codex CLI. Verify the executable or your installation.");
            });
            if(detail!=null)await detail;
        }
        return Run();
    }
    private Task Adopt(Installation verified,string help,bool force,Installation? previous)
    {
        bool changed=previous!=null && (previous.Version!=verified.Version || previous.Path!=verified.Path);
        var prior=settings.CodexPath;
        cli=verified; settings.CodexPath=cli.Path;
        if(CodexPathBox.Text==prior || CodexPathBox.Text.Length==0)CodexPathBox.Text=cli.Path;
        if(changed)
        {
            StatusBar.Text="Codex changed. Checking the new command interface.";
            ResetAccess(); channel=null;release=null;ClearInventory();permission=WorkspacePermission.Unknown;
        }
        var basic=CapabilityEngine.Parse(verified.Path,verified.Version,"",help);
        if(changed || caps==null || !basic.Options.SequenceEqual(caps.Options) || !basic.Commands.SequenceEqual(caps.Commands) ||
            !basic.Sandboxes.SequenceEqual(caps.Sandboxes) || !basic.Approvals.SequenceEqual(caps.Approvals))
        {
            caps=basic;
            ApplyCapabilities(true);
        }
        RenderState();RenderInstruments();
        return CheckCapabilities(verified,help,force||changed);
    }
    private async Task CheckCapabilities(Installation verified,string help,bool force)
    {
        var selected=settings.Snapshot();
        await Check(Instrument.Capabilities,32,token=>capabilityEngine.Inspect(LauncherIdentity.CheckedSelection(selected),verified,help,force,token),result=>
        {
            caps=result;
            CapabilitiesText.Text=caps.Summary();
            ApplyCapabilities(false);
            return (InstrumentState.AVAILABLE,$"{caps.Commands.Length} commands • {caps.Options.Length} main options");
        });
        if(closing || cli?.Path!=verified.Path || caps==null)return;
        if(readiness[Instrument.Capabilities].State!=InstrumentState.AVAILABLE)
        {
            LaunchLimit.Text="Extended checks did not finish. Basic launch remains available. Retry in Diagnostics.";
            return;
        }
        await CheckAuth();
    }
    private Task CheckAuth()
    {
        if(login.IsActive)return Task.CompletedTask;
        var copy=settings.Snapshot();
        bool available=caps?.Has("login status")==true;
        return Check(Instrument.Authentication,10,async token=>
        {
            if(!available)return new AuthStatus(AuthState.Error,"This CLI has no verified login status operation.");
            Settings checkedCopy;
            try{checkedCopy=LauncherIdentity.CheckedSelection(copy);}
            catch(InvalidOperationException){return new AuthStatus(AuthState.Error,"The launcher changed. Verify Codex in Installation Center before checking sign-in.");}
            return AuthStatus.Parse(await Processes.Run(Processes.Codex(Discovery.ProbeSettings(checkedCopy,copy.CodexPath),false,"login","status"),8,token));
        },result=>{
            auth=result;AuthText.Text=result.Message;
            return (auth.State switch { AuthState.ApiKey or AuthState.ChatGpt=>InstrumentState.AVAILABLE,AuthState.Unauthenticated=>InstrumentState.AUTH_REQUIRED,_=>InstrumentState.DEGRADED},auth.Message);
        });
    }

    private async void RefreshClick(object sender,RoutedEventArgs e)=>await Refresh(true);
    private async void AuthCheckClick(object sender,RoutedEventArgs e)=>await CheckAuth();
    private async void RevalidateClick(object sender,RoutedEventArgs e)=>await Refresh(true);
    private void CancelChecks(object sender,RoutedEventArgs e)
    {
        readiness.Cancel();StatusBar.Text="Cancellation requested. Previously verified tools remain available for rechecking at launch.";
    }
    private void CancelOneClick(object sender,RoutedEventArgs e)
    {
        if(StateList.SelectedItem is InstrumentStatus s)readiness.Cancel(s.Instrument);
    }
    private async void RetryClick(object sender,RoutedEventArgs e)
    {
        if(StateList.SelectedItem is not InstrumentStatus s)return;
        await (s.Instrument switch
        {
            Instrument.Codex or Instrument.Capabilities=>CheckCli(true,revision),
            Instrument.PowerShell=>CheckShell(),Instrument.Terminal=>CheckTerminal(),Instrument.Browser=>CheckBrowser(),
            Instrument.CodexHome=>CheckHome(),Instrument.Authentication=>CheckAuth(),Instrument.Guardian=>CheckGuardian(),
            Instrument.Infrastructure=>CheckInfrastructure(),Instrument.Sessions=>ListSessions(null),
            Instrument.Updates=>CheckUpdates(),_=>CheckUtility(s.Instrument)
        });
    }
}
