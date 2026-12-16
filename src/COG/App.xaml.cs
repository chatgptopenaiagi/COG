using System.Windows;
using System.Threading;

namespace Cog;
public partial class App : Application
{
    private Mutex? instance;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 2 && e.Args[0] == "--device-code-terminal")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            await DeviceCodeTerminal.RunClient(e.Args[1]);
            Shutdown(); return;
        }
        var arguments = e.Args;
        if (arguments.Length >= 2 && arguments[0] == "--profile")
        {
            try { LocalData.SelectProfile(arguments[1]); arguments = arguments.Skip(2).ToArray(); }
            catch { MessageBox.Show("Supply an accessible absolute application profile folder.", "COG"); Shutdown(); return; }
        }
        if(arguments.Length>0 && arguments[0]=="--private-tools")
        {
            LocalData.SelectPrivateTools();
            arguments=arguments.Skip(1).ToArray();
        }
        var profileId = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(LocalData.Root.ToUpperInvariant())))[..16];
        instance = new Mutex(true, "Global\\COG-" + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value + "-" + profileId, out bool first);
        if (!first) { MessageBox.Show("COG is already running.", "COG"); Shutdown(); return; }
        DispatcherUnhandledException += (_, args) => { args.Handled = true; MessageBox.Show("COG could not complete that operation. Check paths, permissions, and dependency status. Secret-bearing error details are not logged.", "COG", MessageBoxButton.OK, MessageBoxImage.Warning); };
        if (arguments.Length == 3 && arguments[0] == "--device-login" && arguments[1] == "--codex-home")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                var settings = Settings.Load();
                if (!System.IO.Path.IsPathFullyQualified(arguments[2])) throw new InvalidOperationException();
                string home = System.IO.Path.GetFullPath(arguments[2]);
                if (home.TrimEnd('\\').Equals(System.IO.Path.GetFullPath(settings.CodexHome).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
                System.IO.Directory.CreateDirectory(home);
                settings.CodexHome = home;
                var shells = await Discovery.PowerShell(settings.PowerShellPath);
                settings.PowerShellPath = shells.FirstOrDefault(p => p.Eligible)?.Path ?? "";
                var codexes = await Discovery.Codex(settings);
                var selected=codexes.First(p=>p.Eligible);
                settings.CodexPath = selected.Path;
                var probe=await Task.Run(()=>Discovery.Verify(Discovery.Classify(selected.Path,"Isolated device login")!,settings,default,automatic:true));
                if(!probe.Install.Eligible)throw new InvalidOperationException();
                var support=await new CapabilityEngine(LocalData.Root).Inspect(settings,selected,probe.Help,false,default);
                if(!support.Has("login status") || !support.Has("device login") || !support.Has("credential store override"))throw new InvalidOperationException();
                if(!Browser.Supported(settings.BrowserPath))settings.BrowserPath=Discovery.Browsers().FirstOrDefault()??"";
                using var login = new LoginCoordinator();
                var dialog = new DeviceLoginWindow(settings, login, fileCredentials: true);
                dialog.ShowDialog(); await dialog.Completion;
            }
            catch { MessageBox.Show("Select valid local tools in COG first, and supply a separate absolute Codex home.", "COG", MessageBoxButton.OK, MessageBoxImage.Warning); }
            Shutdown(); return;
        }
        if (arguments.Length != 0) { MessageBox.Show("Unsupported COG arguments.", "COG"); Shutdown(); return; }
        new MainWindow().Show();
    }
    protected override void OnExit(ExitEventArgs e) { instance?.Dispose(); base.OnExit(e); }
}
