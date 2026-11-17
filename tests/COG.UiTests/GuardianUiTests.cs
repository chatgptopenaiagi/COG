using Cog;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal static class GuardianUiTests
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr window, int id);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    private static async Task Answer(bool yes)
    {
        for (int i = 0; i < 100; i++)
        {
            var window = FindWindow("#32770", "COG — confirm action");
            if (window != IntPtr.Zero) { GetWindowThreadProcessId(window, out uint pid); if (pid == Environment.ProcessId) { SendMessage(GetDlgItem(window, yes ? 6 : 7), 0xF5, IntPtr.Zero, IntPtr.Zero); return; } }
            await Task.Delay(50);
        }
        throw new TimeoutException("Confirmation was not shown.");
    }
    private static async Task Until(Func<bool> condition, int seconds = 40)
    { var end = DateTime.UtcNow.AddSeconds(seconds); while (!condition()) { if (DateTime.UtcNow > end) throw new TimeoutException(); await Task.Delay(100); } }
    public static async Task Run(string root, string shell, Action<string, bool> check)
    {
        string profile = Path.Combine(root, "guardian-ui-profile"); LocalData.SelectProfile(profile);
        string home = Path.Combine(root, "guardian-ui-home"); Directory.CreateDirectory(home);
        string configuration = Path.Combine(home, "config.toml"); File.WriteAllText(configuration, "[tui.model_availability_nux]\n\"synthetic-model\" = 1\n");
        string cli = Path.Combine(root, "guardian-ui-cli.ps1");
        File.WriteAllText(cli, """
            param([Parameter(ValueFromRemainingArguments=$true)][string[]]$Rest)
            if($Rest -contains '--version'){Write-Output 'codex-cli 0.169.0';exit 0}
            if($Rest -contains 'prompt-input'){
                if(($Rest -join ' ') -match 'windows.sandbox="mxc"'){Write-Output 'sandbox_mode` is `workspace-write`'}else{Write-Output 'sandbox_mode` is `read-only`'};exit 0
            }
            if($Rest -contains 'sandbox'){& (Join-Path $PSHOME 'pwsh.exe') -NoProfile -Command $Rest[-1];exit $LASTEXITCODE}
            Write-Output 'Not logged in';exit 1
            """);
        var settings = new Settings { PowerShellPath = shell, CodexPath = cli, CodexHome = home, WorkingDirectory = root };
        settings.Save();
        var window = new MainWindow();
        T Find<T>(string name) where T : class => (T)window.FindName(name);
        void Invoke(string method) => typeof(MainWindow).GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [window, new RoutedEventArgs()]);
        try
        {
            window.Show(); await Until(() => Find<TextBlock>("HomeStatus").Text.Contains("PowerShell:"));
            check("Beginner screen shows six understandable statuses", Find<TextBlock>("HomeStatus").Text.Split('\n').Length == 6 && Find<TextBlock>("HomeStatus").Text.Contains("Login Required"));
            check("Nine navigation destinations available", Find<TabControl>("Navigation").Items.Count == 9);
            check("Beginner hides expert terminal options", Find<StackPanel>("ExpertTerminal").Visibility == Visibility.Collapsed);
            Find<ComboBox>("ModeChoice").SelectedIndex = 1;
            check("Expert mode exposes paths and terminal controls", Find<StackPanel>("ExpertTerminal").Visibility == Visibility.Visible && Find<TextBox>("EnvironmentText").Text.Contains(home));
            check("Expert mode does not enable full access", Find<CheckBox>("FullAccess").IsChecked != true);
            Find<CheckBox>("FullAccess").IsChecked = true; Find<ComboBox>("ModeChoice").SelectedIndex = 0; Find<ComboBox>("ModeChoice").SelectedIndex = 1;
            check("Mode switches clear full-access selection and preserve project", Find<CheckBox>("FullAccess").IsChecked != true && Find<TextBox>("WorkingPath").Text == root);
            Invoke("PreviewTerminalClick");
            check("Expert preview shows same home and normal sandbox", Find<TextBox>("TerminalPreview").Text.Contains(home) && Find<TextBox>("TerminalPreview").Text.Contains("workspace-write"));
            Find<CheckBox>("ThemeChoice").IsChecked = true;
            check("Dark theme updates application resources", ((SolidColorBrush)Application.Current.Resources["Surface"]).Color == (Color)ColorConverter.ConvertFromString("#18242E"));
            Find<CheckBox>("ThemeChoice").IsChecked = false;
            check("Light theme restores application resources", ((SolidColorBrush)Application.Current.Resources["Surface"]).Color == (Color)ColorConverter.ConvertFromString("#F3F6F8"));
            check("Guardian lists diagnoses and recovery suggestions", Find<ListBox>("FindingsList").Items.Count >= 15 && Find<ListBox>("FindingsList").Items.OfType<HealthFinding>().Any(f => f.Recovery == RecoveryRecipe.CodexLogin));
            check("Beginner sees workspace permission discrepancy", Find<TextBlock>("HomeStatus").Text.Contains("Needs Attention — workspace permissions") && Find<ListBox>("FindingsList").Items.OfType<HealthFinding>().Any(f => f.Recovery == RecoveryRecipe.WorkspacePermissions));
            Find<ComboBox>("RecipeChoice").SelectedItem = RecoveryRecipe.PowerShellSelection; Invoke("PrepareRecoveryClick");
            check("Recovery preview includes diagnosis and exact executable", Find<TextBox>("RecoveryPreview").Text.Contains("DIAGNOSIS") && Find<TextBox>("RecoveryPreview").Text.Contains(shell));
            string before = new SettingsStore(profile).Fingerprint;
            var answer = Task.Run(() => Answer(false)); Invoke("ApplyRecoveryClick"); await answer;
            check("Declined GUI repair preserves settings", new SettingsStore(profile).Fingerprint == before);
            answer = Task.Run(() => Answer(true)); Invoke("ApplyRecoveryClick"); await answer;
            await Until(() => Find<TextBlock>("RecoveryOutcome").Text.StartsWith("Recovered:"));
            check("Authorized GUI recovery verifies result and creates backup", new SettingsStore(profile).Backups().Count > 0 && Find<TextBlock>("RecoveryOutcome").Text.Contains("verification"));
            await Until(() => Find<TextBlock>("StatusBar").Text.StartsWith("Checks complete"));
            Find<ComboBox>("RecipeChoice").SelectedItem = RecoveryRecipe.WorkspacePermissions; Invoke("PrepareRecoveryClick");
            check("Workspace recovery preview keeps restriction and discloses fixture writes", Find<TextBox>("RecoveryPreview").Text.Contains("windows.sandbox=\"mxc\"") && Find<TextBox>("RecoveryPreview").Text.Contains("workspace-write") && Find<TextBox>("RecoveryPreview").Text.Contains("disposable"));
            answer = Task.Run(() => Answer(true)); Invoke("ApplyRecoveryClick"); await answer;
            await Until(() => new SettingsStore(profile).Load().UseMxcSandbox && Find<CheckBox>("MxcChoice").IsChecked == true &&
                Find<ListBox>("FindingsList").Items.OfType<HealthFinding>().Single(f => f.Check == HealthCheck.WorkspacePermissions).Status == HealthStatus.Ready &&
                Find<TextBlock>("StatusBar").Text.StartsWith("Checks complete"), 60);
            check("GUI workspace recovery verifies exact probe and updates effective context", Find<CheckBox>("MxcChoice").IsChecked == true && Find<ListBox>("FindingsList").Items.OfType<HealthFinding>().Single(f => f.Check == HealthCheck.WorkspacePermissions).Status == HealthStatus.Ready);
            File.WriteAllText(configuration, "[tui.model_availability_nux]\n\"synthetic-model\" = 3\n");
            Invoke("RefreshClick");
            await Until(() => Find<ListBox>("FindingsList").Items.OfType<HealthFinding>().Any(f => f.Check == HealthCheck.ConfigurationChanged && f.Status == HealthStatus.Changed));
            var configurationFinding = Find<ListBox>("FindingsList").Items.OfType<HealthFinding>().Single(f => f.Check == HealthCheck.ConfigurationChanged);
            check("Native Guardian explains changed configuration without claiming corruption", configurationFinding.Explanation.Contains("CONFIGURATION CHANGED") && configurationFinding.Explanation.Contains("No repair is required") && configurationFinding.Recovery is null);
            check("Native configuration diagnostic preserves healthy file", File.ReadAllText(configuration).Contains("= 3"));
            Invoke("CopyDiagnosticsClick");
            string json = Clipboard.GetText(); using var doc = JsonDocument.Parse(json);
            check("GUI diagnostic export is structured and sanitized", doc.RootElement.GetProperty("checks").GetArrayLength() >= 15 && !json.Contains(home) && !json.Contains(cli));
            check("Diagnostics have timestamp category outcome", doc.RootElement.GetProperty("events")[0].TryGetProperty("Timestamp", out _) && doc.RootElement.GetProperty("events")[0].TryGetProperty("Outcome", out _));
            check("Monitoring remains opt-in", Find<CheckBox>("MonitorChoice").IsChecked != true);
            window.Width = 850; window.Height = 620; window.UpdateLayout();
            check("GUI supports minimum-size responsive layout", window.ActualWidth == 850 && window.ActualHeight == 620 && Find<TabControl>("Navigation").ActualHeight > 300);
            check("Keyboard and accessibility names exist", System.Windows.Automation.AutomationProperties.GetName(Find<TextBox>("WorkingPath")) == "Project folder" && Find<ComboBox>("ModeChoice").Focusable);
            check("Simulated onboarding exposes login, folder, terminal and task instructions", Find<Button>("LoginButton").IsEnabled && Find<Button>("TerminalButton").IsEnabled && Find<TextBlock>("HomeStatus").Text.Contains("Codex CLI: Ready"));
        }
        finally { window.Close(); }
        check("Clean GUI exit removes startup marker", !File.Exists(Path.Combine(profile, "session.running")));
        check("GUI tests never create authentication files", !File.Exists(Path.Combine(home, "auth.json")));
    }
}
