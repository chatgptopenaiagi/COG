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
        instance = new Mutex(true, "Global\\COG-" + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value, out bool first);
        if (!first) { MessageBox.Show("COG is already running.", "COG"); Shutdown(); return; }
        DispatcherUnhandledException += (_, args) => { args.Handled = true; MessageBox.Show("COG could not complete that operation. Check paths, permissions, and dependency status. Secret-bearing error details are not logged.", "COG", MessageBoxButton.OK, MessageBoxImage.Warning); };
        if (e.Args.Length == 3 && e.Args[0] == "--device-login" && e.Args[1] == "--codex-home")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                var settings = Settings.Load();
                if (!System.IO.Path.IsPathFullyQualified(e.Args[2])) throw new InvalidOperationException();
                string home = System.IO.Path.GetFullPath(e.Args[2]);
                if (home.TrimEnd('\\').Equals(System.IO.Path.GetFullPath(settings.CodexHome).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
                System.IO.Directory.CreateDirectory(home);
                settings.CodexHome = home;
                var shells = await Discovery.PowerShell(settings.PowerShellPath);
                settings.PowerShellPath = shells.First(p => p.Eligible).Path;
                var codexes = await Discovery.Codex(settings);
                settings.CodexPath = codexes.First(p => p.Eligible).Path;
                if (!settings.UngoogledConfirmed || !Browser.IsChromium(settings.BrowserPath)) throw new InvalidOperationException();
                using var login = new LoginCoordinator();
                var dialog = new DeviceLoginWindow(settings, login, fileCredentials: true);
                dialog.ShowDialog(); await dialog.Completion;
            }
            catch { MessageBox.Show("Select valid local tools in COG first, and supply a separate absolute Codex home.", "COG", MessageBoxButton.OK, MessageBoxImage.Warning); }
            Shutdown(); return;
        }
        if (e.Args.Length != 0) { MessageBox.Show("Unsupported COG arguments.", "COG"); Shutdown(); return; }
        new MainWindow().Show();
    }
    protected override void OnExit(ExitEventArgs e) { instance?.Dispose(); base.OnExit(e); }
}
