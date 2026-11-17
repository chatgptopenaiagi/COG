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
        try { settings = Settings.Load(); } catch { StatusBar.Text = "Settings need attention. Defaults are in use for this session; open Recovery to repair them."; }
        ModeChoice.SelectedIndex = settings.ExpertMode ? 1 : 0;
        ThemeChoice.IsChecked = settings.DarkTheme;
        RecipeChoice.ItemsSource = Enum.GetValues<RecoveryRecipe>(); RecipeChoice.SelectedIndex = 0;
        WorkingPath.Text = settings.WorkingDirectory;
        Loaded += async (_, _) => { try { previousStartupFailed = startup.Begin(); Event(Activity.Started, "Checking your local tools…"); await Refresh(true); } catch { StatusBar.Text = "COG's data folder is inaccessible. Close COG and launch with --profile followed by an accessible absolute folder."; } };
        monitor.Tick += async (_, _) => await Refresh(false);
        revealTimer.Tick += (_, _) => HideSecret();
        clipboardTimer.Tick += (_, _) => ClearClipboard();
        Deactivated += (_, _) => HideSecret();
        Closing += (_, _) => { lifetime.Cancel(); monitor.Stop(); login.Dispose(); HideSecret(); ClearClipboard(); SecretInput.Clear(); try { startup.Complete(); } catch { } };
    }
    private void Event(Activity activity, string message)
    {
        StatusBar.Text = message;
        try { log.Write(activity); history.Add(activity.ToString().StartsWith("Login") ? DiagnosticCategory.Authentication : DiagnosticCategory.Application, activity == Activity.OperationFailed ? DiagnosticOutcome.Failed : DiagnosticOutcome.Completed); UpdateHistory(); }
        catch { StatusBar.Text += " Diagnostic history could not be updated."; }
    }
    private void Error(string message) { Event(Activity.OperationFailed, message); MessageBox.Show(this, message, "COG", MessageBoxButton.OK, MessageBoxImage.Warning); }
    private bool Confirm(string message) => MessageBox.Show(this, message, "COG — confirm action", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    private async Task Refresh(bool discover)
    {
        if (refreshing || login.IsActive) return;
        refreshing = true; monitor.Stop(); StatusBar.Text = "Guardian is checking your computer…";
        try
        {
            if (discover)
            {
                var shells = await Discovery.PowerShell(settings.PowerShellPath, lifetime.Token);
                var selectedShell = shells.FirstOrDefault(s => s.Eligible && s.Path.Equals(settings.PowerShellPath, StringComparison.OrdinalIgnoreCase)) ?? shells.FirstOrDefault(s => s.Eligible);
                if (string.IsNullOrEmpty(settings.PowerShellPath) && selectedShell is not null) settings.PowerShellPath = selectedShell.Path;
                var codexes = File.Exists(settings.PowerShellPath) ? await Discovery.Codex(settings, lifetime.Token) : [];
                var selectedCodex = codexes.FirstOrDefault(s => s.Eligible && s.Path.Equals(settings.CodexPath, StringComparison.OrdinalIgnoreCase)) ?? codexes.FirstOrDefault(s => s.Eligible);
                if (string.IsNullOrEmpty(settings.CodexPath) && selectedCodex is not null) settings.CodexPath = selectedCodex.Path;
                BrowserChoices.ItemsSource = await Task.Run(Discovery.Browsers);
                FillSettings();
                DiscoveryText.Text = "PowerShell candidates (PATH entries are also checked)\n" + string.Join("\n", shells) + "\n\nCodex CLI candidates\n" + string.Join("\n", codexes);
            }
            report = await guardian.Check(settings, LocalData.Root, previousStartupFailed, lifetime.Token);
            FindingsList.ItemsSource = report.Findings;
            EnvironmentText.Text = report.TechnicalDetails;
            ready = report.Findings.Where(f => f.Check is HealthCheck.CodexExecutable or HealthCheck.PowerShellExecutable).All(f => f.Status == HealthStatus.Ready);
            AuthText.Text = report.Findings.Single(f => f.Check == HealthCheck.Authentication).Explanation;
            CheckedText.Text = "Last checked " + report.CheckedAt.ToLocalTime().ToString("HH:mm:ss");
            string Status(HealthCheck check, string good, string bad) => report.Findings.Single(f => f.Check == check).Status == HealthStatus.Ready ? good : bad;
            bool permissionsNeedAttention = report.Findings.Single(f => f.Check == HealthCheck.WorkspacePermissions).Status == HealthStatus.NeedsAttention;
            HomeStatus.Text = "PowerShell: " + Status(HealthCheck.PowerShellExecutable, "Ready", "Needs Attention") + "\nCodex CLI: " + Status(HealthCheck.CodexExecutable, "Ready", "Needs Attention") + "\nChatGPT: " + Status(HealthCheck.Authentication, "Connected", "Login Required / Needs Attention") + "\nBrowser: " + Status(HealthCheck.BrowserExecutable, "Ready", "Needs Attention") + "\nGitHub: " + Status(HealthCheck.GithubAuthentication, "Connected", "Not Connected") + "\nCredential Vault: " + Status(HealthCheck.VaultAccess, "Protected", "Needs Attention");
            GithubText.Text = report.Findings.Single(f => f.Check == HealthCheck.GithubAuthentication).Explanation + "\n" + report.Findings.Single(f => f.Check == HealthCheck.GitConfiguration).Explanation;
            if (permissionsNeedAttention) HomeStatus.Text = HomeStatus.Text.Replace("Codex CLI: Ready", "Codex CLI: Needs Attention — workspace permissions");
            foreach (var finding in report.Findings) history.Add(finding.Category, finding.Status == HealthStatus.Changed ? DiagnosticOutcome.ConfigurationChanged : finding.Status == HealthStatus.Ready ? DiagnosticOutcome.Ready : DiagnosticOutcome.NeedsAttention);
            Event(Activity.Refreshed, "Checks complete. Review Guardian for explanations and Recovery for available actions.");
        }
        catch { if (!lifetime.IsCancellationRequested) { HomeStatus.Text = "Needs Attention: a local check could not complete. Your data has been preserved."; Event(Activity.OperationFailed, "Check paths and access permissions in Settings."); } }
        finally { refreshing = false; if (settings.MonitorEnabled && !lifetime.IsCancellationRequested) { monitor.Interval = TimeSpan.FromSeconds(Math.Clamp(settings.PollSeconds, 30, 3600)); monitor.Start(); } }
    }
    private async void RefreshClick(object sender, RoutedEventArgs e) => await Refresh(true);
    private void ChooseWorkingClick(object sender, RoutedEventArgs e) { var dialog = new OpenFolderDialog(); if (dialog.ShowDialog(this) == true) WorkingPath.Text = dialog.FolderName; }
    private void ChooseBrowserClick(object sender, RoutedEventArgs e) { var dialog = new OpenFileDialog { Filter = "Chromium executable|chrome.exe" }; if (dialog.ShowDialog(this) == true) { BrowserChoices.Text = dialog.FileName; ConfirmUngoogled.IsChecked = false; } }
    private async void SaveSettingsClick(object sender, RoutedEventArgs e)
    {
        if (login.IsActive || refreshing) { Error("Wait for the current check or login to finish."); return; }
        try
        {
            var candidate = ReadSettings();
            var plan = recovery.Prepare(candidate.UseMxcSandbox ? RecoveryRecipe.WorkspacePermissions : RecoveryRecipe.DamagedSettings, candidate);
            if (!Confirm(plan.Explanation + "\n\n" + plan.Preview)) return;
            var result = await recovery.Execute(plan, true, lifetime.Token);
            if (!result.Recovered) { Error(result.Explanation); return; }
            settings = new SettingsStore(LocalData.Root).Load(); FillSettings(); await Refresh(true); Event(Activity.SettingsSaved, result.Explanation);
        }
        catch { Error("Settings were not saved. Check paths, folder access and the check interval."); }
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
        ApplyTerminalOptions(); bool full = settings.ExpertMode && FullAccess.IsChecked == true;
        if (full && !Confirm("Open Codex with full filesystem access? Commands still use on-request approval. Windows privileges will not be elevated.")) return;
        if (!full && !Confirm("Open the official Codex CLI in the selected project folder? You will review and authorize its actions in the visible terminal.")) return;
        FullAccess.IsChecked = false;
        try { Process.Start(Processes.Terminal(settings, full))?.Dispose(); Event(Activity.TerminalOpened, full ? "Full-access Codex terminal opened." : "Codex terminal opened in normal mode."); }
        catch { Error("Could not start the Codex terminal."); }
    }
    private async void LoginClick(object sender, RoutedEventArgs e)
    {
        if (!await ValidateLaunch()) return;
        if (!settings.UngoogledConfirmed || !Browser.IsChromium(settings.BrowserPath)) { Error("Save a valid Ungoogled Chromium selection in Settings first."); return; }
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
    private void RevealClick(object sender, RoutedEventArgs e) { if (Selected is not { } entry || !Confirm("Reveal this credential on screen for 15 seconds?")) return; try { Revealed.Text = vault.Reveal(entry.Id); revealTimer.Stop(); revealTimer.Start(); Event(Activity.VaultRevealed, "Secret revealed for 15 seconds or until COG loses focus."); } catch { Error("Could not unlock the selected credential."); } }
    private void CopyClick(object sender, RoutedEventArgs e) { if (Selected is not { } entry || !Confirm("Copy this credential for 30 seconds? Other applications and clipboard history may retain it.")) return; try { ClearClipboard(); clipboardSecret = vault.Reveal(entry.Id); Clipboard.SetText(clipboardSecret); clipboardTimer.Start(); Event(Activity.VaultCopied, "Copied for 30 seconds. Clipboard history and other applications may retain copied values."); } catch { Error("The clipboard is unavailable."); } }
    private void VaultSelection(object sender, SelectionChangedEventArgs e) => HideSecret();
    private void TabChanged(object sender, SelectionChangedEventArgs e) { if (e.Source is TabControl && Revealed is not null) { HideSecret(); SecretInput.Clear(); if (Navigation.SelectedIndex == 5) LoadVault(); } }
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

