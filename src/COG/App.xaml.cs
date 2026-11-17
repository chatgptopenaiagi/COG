using System.Windows;
using System.Threading;

namespace Cog;
public partial class App : Application
{
    private Mutex? instance;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        instance = new Mutex(true, "Global\\COG-" + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value, out bool first);
        if (!first) { MessageBox.Show("COG is already running.", "COG"); Shutdown(); return; }
        DispatcherUnhandledException += (_, args) => { args.Handled = true; MessageBox.Show("COG could not complete that operation. Check paths, permissions, and dependency status. Secret-bearing error details are not logged.", "COG", MessageBoxButton.OK, MessageBoxImage.Warning); };
        new MainWindow().Show();
    }
    protected override void OnExit(ExitEventArgs e) { instance?.Dispose(); base.OnExit(e); }
}
