using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Cog;
public partial class MainWindow : Window
{
    private Settings settings = new();
    private readonly Vault vault = new(LocalData.Root);
    private readonly ActivityLog log = new(LocalData.Root);
    private readonly LoginCoordinator login = new();
    private readonly DispatcherTimer monitor = new();
    private readonly DispatcherTimer revealTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer clipboardTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private bool refreshing;
    private Guid? editing;
    private string? clipboardSecret;
    private bool ready;
    public MainWindow()
    {
        InitializeComponent();
        try { settings = Settings.Load(); } catch { StatusBar.Text = "Settings could not be loaded; defaults are in use. Save to repair."; }
        WorkingPath.Text = settings.WorkingDirectory;
        Loaded += async (_, _) => { log.Write(Activity.Started); LoadVault(); await Refresh(true); };
        monitor.Tick += async (_, _) => await Refresh(false);
        revealTimer.Tick += (_, _) => HideSecret();
        clipboardTimer.Tick += (_, _) => ClearClipboard();
        Deactivated += (_, _) => HideSecret();
        Closing += (_, _) => { monitor.Stop(); login.Dispose(); HideSecret(); ClearClipboard(); SecretInput.Clear(); };
    }
    private void Event(Activity activity, string message) { log.Write(activity); StatusBar.Text = message; LogText.Text = File.Exists(log.FilePath) ? File.ReadAllText(log.FilePath) : ""; }
    private void Error(string message) { Event(Activity.OperationFailed, message); MessageBox.Show(this, message, "COG", MessageBoxButton.OK, MessageBoxImage.Warning); }
    private bool Confirm(string message) => MessageBox.Show(this, message, "COG — confirm action", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    private async Task Refresh(bool discover)
    {
        if (refreshing || login.IsActive) return;
        refreshing = true;
        try
        {
            if (discover)
            {
                ready = false;
                var shells = await Discovery.PowerShell(settings.PowerShellPath);
                var selectedShell = shells.FirstOrDefault(s => s.Eligible && s.Path.Equals(settings.PowerShellPath, StringComparison.OrdinalIgnoreCase)) ?? shells.FirstOrDefault(s => s.Eligible);
                if (selectedShell is null) { AuthText.Text = "PowerShell 7.7+ required"; return; }
                settings.PowerShellPath = selectedShell.Path;
                var codexes = await Discovery.Codex(settings);
                var selectedCodex = codexes.FirstOrDefault(s => s.Eligible && s.Path.Equals(settings.CodexPath, StringComparison.OrdinalIgnoreCase)) ?? codexes.FirstOrDefault(s => s.Eligible);
                if (selectedCodex is null) { AuthText.Text = "Official Codex CLI required"; return; }
                settings.CodexPath = selectedCodex.Path;
                var browsers = Discovery.Browsers(); BrowserChoices.ItemsSource = browsers;
                if (string.IsNullOrEmpty(settings.BrowserPath)) settings.BrowserPath = browsers.FirstOrDefault() ?? "";
                BrowserChoices.Text = settings.BrowserPath; ConfirmUngoogled.IsChecked = settings.UngoogledConfirmed;
                CodexPathBox.Text = settings.CodexPath; PowerShellPathBox.Text = settings.PowerShellPath;
                CodexHomeBox.Text = settings.CodexHome; PollBox.Text = settings.PollSeconds.ToString();
                DefaultBrowserText.Text = "Windows HTTPS handler: " + (Browser.DefaultHttps() is { Length: > 0 } handler ? handler : "unavailable");
                DiscoveryText.Text = "PowerShell\n" + string.Join("\n", shells) + "\n\nCodex CLI\n" + string.Join("\n", codexes);
                EnvironmentText.Text = $"CODEX CLI VERSION        {selectedCodex.Version}\nCODEX EXECUTABLE PATH    {settings.CodexPath}\nPOWERSHELL VERSION       {selectedShell.Version}\nPOWERSHELL PATH          {settings.PowerShellPath}\nACTIVE CODEX HOME        {settings.CodexHome}";
                var github = await Github.Check(); GithubText.Text = $"Git: {github.GitVersion}\nGitHub CLI: {github.GhVersion}\nAccount: {github.Account}\nSession: {(github.Authenticated ? "Authenticated via GitHub CLI" : "Unavailable / login required")}";
                ready = true;
            }
            if (ready)
            {
                var status = AuthStatus.Parse(await Processes.Run(Processes.Codex(settings, false, "login", "status")));
                AuthText.Text = status.Message; CheckedText.Text = "Last checked " + DateTime.Now.ToString("HH:mm:ss") + " · local CLI status";
            }
            Event(Activity.Refreshed, "Local status refreshed.");
        }
        catch { AuthText.Text = "Authentication / dependency check error"; Event(Activity.OperationFailed, "Check the selected paths and access permissions."); }
        finally { refreshing = false; monitor.Interval = TimeSpan.FromSeconds(Math.Clamp(settings.PollSeconds, 30, 3600)); monitor.Start(); }
    }
    private async void RefreshClick(object sender, RoutedEventArgs e) => await Refresh(true);
    private void ChooseWorkingClick(object sender, RoutedEventArgs e) { var dialog = new OpenFolderDialog(); if (dialog.ShowDialog(this) == true) WorkingPath.Text = dialog.FolderName; }
    private void ChooseBrowserClick(object sender, RoutedEventArgs e) { var dialog = new OpenFileDialog { Filter = "Chromium executable|chrome.exe" }; if (dialog.ShowDialog(this) == true) { BrowserChoices.Text = dialog.FileName; ConfirmUngoogled.IsChecked = false; } }
    private async void SaveSettingsClick(object sender, RoutedEventArgs e)
    {
        if (login.IsActive || refreshing) { Error("Wait for the current check or login to finish."); return; }
        try
        {
            var candidate = new Settings { CodexPath = CodexPathBox.Text.Trim(), PowerShellPath = PowerShellPathBox.Text.Trim(), BrowserPath = BrowserChoices.Text.Trim(), UngoogledConfirmed = ConfirmUngoogled.IsChecked == true, CodexHome = CodexHomeBox.Text.Trim(), WorkingDirectory = WorkingPath.Text.Trim(), PollSeconds = int.Parse(PollBox.Text) };
            if (!(await Discovery.PowerShell(candidate.PowerShellPath)).Any(p => p.Path.Equals(candidate.PowerShellPath, StringComparison.OrdinalIgnoreCase) && p.Eligible)) throw new InvalidOperationException();
            if (!(await Discovery.Codex(candidate)).Any(p => p.Path.Equals(candidate.CodexPath, StringComparison.OrdinalIgnoreCase) && p.Eligible)) throw new InvalidOperationException();
            if (candidate.BrowserPath.Length > 0 && !Browser.IsChromium(candidate.BrowserPath)) throw new InvalidOperationException();
            candidate.Save(); settings = candidate; await Refresh(true); Event(Activity.SettingsSaved, "Validated settings saved.");
        }
        catch { Error("Settings were not saved. Verify executable paths, PowerShell 7.7+, Chromium, working directory, absolute Codex home, and a 30–3600 second interval."); }
    }
    private async Task<bool> ValidateLaunch()
    {
        if (!ready || refreshing || login.IsActive) { Error("Wait for discovery or login to finish; required tools must be available."); return false; }
        if (!Directory.Exists(WorkingPath.Text)) { Error("Select an existing working directory."); return false; }
        settings.WorkingDirectory = WorkingPath.Text;
        var shell = await Processes.Run(Processes.StartInfo(settings.PowerShellPath, "-NoProfile", "-Command", "$PSVersionTable.PSVersion.ToString()"));
        if (shell.ExitCode != 0 || Discovery.ParseVersion(shell.Output) < new Version(7, 7)) { Error("PowerShell 7.7 or newer is required."); return false; }
        var codex = await Processes.Run(Processes.Codex(settings, false, "--version"));
        if (codex.ExitCode != 0 || !codex.Output.TrimStart().StartsWith("codex-cli ")) { Error("The selected Codex executable could not be verified."); return false; }
        return true;
    }
    private async void TerminalClick(object sender, RoutedEventArgs e)
    {
        if (!await ValidateLaunch()) return;
        bool full = FullAccess.IsChecked == true;
        if (full && !Confirm("Open Codex with full filesystem access? Commands still use on-request approval. Windows privileges will not be elevated.")) return;
        try { Process.Start(Processes.Terminal(settings, full))?.Dispose(); Event(Activity.TerminalOpened, full ? "Full-access Codex terminal opened." : "Codex terminal opened in normal mode."); }
        catch { Error("Could not start the Codex terminal."); }
    }
    private async void LoginClick(object sender, RoutedEventArgs e)
    {
        if (!await ValidateLaunch()) return;
        if (!settings.UngoogledConfirmed || !Browser.IsChromium(settings.BrowserPath)) { Error("Save a valid Ungoogled Chromium selection in Browser & settings first."); return; }
        bool device = LoginMode.SelectedIndex == 0;
        if (!device && !Browser.CanStandardLogin(settings)) { Error("Windows HTTPS default does not match the selected Chromium. Choose isolated device authorization, or change the default browser yourself in Windows Settings."); return; }
        if (!Confirm("Start official Codex login for the selected Codex home? This may replace its current authentication. Complete authorization interactively; COG will never ask for your ChatGPT password.")) return;
        LoginButton.IsEnabled = false; monitor.Stop();
        try
        {
            Event(Activity.LoginStarted, "Complete sign-in in the COG dialog and Ungoogled Chromium.");
            if (device)
            {
                var dialog = new DeviceLoginWindow(settings, login) { Owner = this };
                dialog.ShowDialog();
                await dialog.Completion;
            }
            else await login.Start(settings, false);
            Event(Activity.LoginFinished, "Login process ended; verifying official status.");
        }
        catch { Error("Login could not start. Verify the browser path and Codex installation."); }
        finally { LoginButton.IsEnabled = true; await Refresh(false); }
    }
    private void CancelLoginClick(object sender, RoutedEventArgs e) { login.Cancel(); Event(Activity.LoginCancelled, "Login cancellation requested. Close its Chromium window when finished."); }
    private void LoadVault() { try { VaultList.ItemsSource = vault.List(); } catch { Error("The vault could not be decrypted. It has been preserved. Use the Windows account that created it."); } }
    private CredentialInfo? Selected => VaultList.SelectedItem as CredentialInfo;
    private void HideSecret() { Revealed.Text = ""; revealTimer.Stop(); }
    private void ClearClipboard()
    {
        try { if (clipboardSecret is not null && Clipboard.ContainsText() && Clipboard.GetText() == clipboardSecret) Clipboard.Clear(); } catch { }
        clipboardSecret = null; clipboardTimer.Stop();
    }
    private void RevealClick(object sender, RoutedEventArgs e) { if (Selected is not { } entry) return; try { Revealed.Text = vault.Reveal(entry.Id); revealTimer.Stop(); revealTimer.Start(); Event(Activity.VaultRevealed, "Secret revealed for 15 seconds or until COG loses focus."); } catch { Error("Could not unlock the selected credential."); } }
    private void CopyClick(object sender, RoutedEventArgs e) { if (Selected is not { } entry) return; try { ClearClipboard(); clipboardSecret = vault.Reveal(entry.Id); Clipboard.SetText(clipboardSecret); clipboardTimer.Start(); Event(Activity.VaultCopied, "Copied for 30 seconds. Clipboard history and other applications may retain copied values."); } catch { Error("The clipboard is unavailable."); } }
    private void VaultSelection(object sender, SelectionChangedEventArgs e) => HideSecret();
    private void TabChanged(object sender, SelectionChangedEventArgs e) { if (e.Source is TabControl && Revealed is not null) { HideSecret(); SecretInput.Clear(); } }
    private void ReplaceClick(object sender, RoutedEventArgs e) { if (Selected is not { } entry || !Confirm("Replace this stored secret? Enter its replacement and save.")) return; editing = entry.Id; CredentialLabel.Text = entry.Label; CredentialUser.Text = entry.Username; CredentialType.SelectedIndex = (int)entry.Kind; SecretInput.Clear(); EditorTitle.Text = "Replace selected credential"; }
    private void DeleteClick(object sender, RoutedEventArgs e) { if (Selected is not { } entry || !Confirm("Permanently delete this credential from COG's vault?")) return; try { vault.Delete(entry.Id); HideSecret(); ClearClipboard(); ClearEditor(); LoadVault(); Event(Activity.VaultDeleted, "Credential deleted."); } catch { Error("Could not update the vault."); } }
    private void ClearEditor() { editing = null; CredentialLabel.Clear(); CredentialUser.Clear(); SecretInput.Clear(); EditorTitle.Text = "Add a credential"; }
    private void ClearEditorClick(object sender, RoutedEventArgs e) => ClearEditor();
    private void SaveCredentialClick(object sender, RoutedEventArgs e)
    {
        try { vault.Save(new(editing ?? Guid.NewGuid(), CredentialLabel.Text.Trim(), CredentialUser.Text.Trim(), (CredentialKind)CredentialType.SelectedIndex, SecretInput.Password)); ClearEditor(); HideSecret(); LoadVault(); Event(Activity.VaultSaved, "Credential encrypted and saved."); }
        catch (InvalidOperationException ex) { Error(ex.Message); }
        catch { Error("Could not save the encrypted vault. Existing vault data has been preserved."); }
        finally { SecretInput.Clear(); }
    }
    private async void UseKeyClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not { Kind: CredentialKind.OpenAiApiKey } entry) { Error("Select an OpenAI API key."); return; }
        if (!await ValidateLaunch() || !Confirm("Replace the selected Codex home's current authentication with this API key using codex login --with-api-key?")) return;
        LoginButton.IsEnabled = false; monitor.Stop();
        try
        {
            if (await login.UseApiKey(settings, () => vault.Reveal(entry.Id)) != 0) throw new InvalidOperationException();
            Event(Activity.LoginFinished, "API-key login finished; verifying status.");
        }
        catch { Error("Codex did not complete API-key login."); }
        finally { LoginButton.IsEnabled = true; await Refresh(false); }
    }
}
