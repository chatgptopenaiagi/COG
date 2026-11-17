using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Cog;

public partial class MainWindow
{
    private readonly GuardianEngine guardian = new();
    private readonly RecoveryEngine recovery = new(LocalData.Root);
    private readonly DiagnosticHistory history = new(LocalData.Root);
    private readonly StartupHealth startup = new(LocalData.Root);
    private readonly CancellationTokenSource lifetime = new();
    private bool previousStartupFailed;
    private GuardianReport? report;
    private RecoveryPlan? recoveryPlan;
    private void FillSettings()
    {
        BrowserChoices.Text = settings.BrowserPath; ConfirmUngoogled.IsChecked = settings.UngoogledConfirmed;
        CodexPathBox.Text = settings.CodexPath; PowerShellPathBox.Text = settings.PowerShellPath;
        CodexHomeBox.Text = settings.CodexHome; PollBox.Text = settings.PollSeconds.ToString();
        MonitorChoice.IsChecked = settings.MonitorEnabled; ModelBox.Text = settings.Model; ProfileBox.Text = settings.CodexProfile; NoAlternate.IsChecked = settings.NoAlternateScreen;
        MxcChoice.IsChecked = settings.UseMxcSandbox;
        DefaultBrowserText.Text = "Windows HTTPS handler: " + Browser.DefaultHttps();
        BackupChoice.ItemsSource = new SettingsStore(LocalData.Root).Backups();
    }
    private Settings ReadSettings()
    {
        var candidate = settings.Snapshot();
        candidate.CodexPath = CodexPathBox.Text.Trim(); candidate.PowerShellPath = PowerShellPathBox.Text.Trim();
        candidate.BrowserPath = BrowserChoices.Text.Trim(); candidate.UngoogledConfirmed = ConfirmUngoogled.IsChecked == true;
        candidate.CodexHome = CodexHomeBox.Text.Trim(); candidate.WorkingDirectory = WorkingPath.Text.Trim();
        candidate.PollSeconds = int.Parse(PollBox.Text); candidate.MonitorEnabled = MonitorChoice.IsChecked == true;
        candidate.UseMxcSandbox = MxcChoice.IsChecked == true;
        candidate.Model = ModelBox.Text.Trim(); candidate.CodexProfile = ProfileBox.Text.Trim(); candidate.NoAlternateScreen = NoAlternate.IsChecked == true;
        candidate.Validate(); return candidate;
    }
    private void ApplyTerminalOptions()
    {
        settings.Model = ModelBox.Text.Trim(); settings.CodexProfile = ProfileBox.Text.Trim(); settings.NoAlternateScreen = NoAlternate.IsChecked == true; settings.Validate();
    }
    private void ModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ExpertTerminal is null) return;
        settings.ExpertMode = ModeChoice.SelectedIndex == 1;
        ExpertTerminal.Visibility = EnvironmentText.Visibility = DiscoveryText.Visibility = settings.ExpertMode ? Visibility.Visible : Visibility.Collapsed;
        FullAccess.IsChecked = false;
    }
    private void ThemeChanged(object sender, RoutedEventArgs e)
    {
        if (ThemeChoice is null) return;
        settings.DarkTheme = ThemeChoice.IsChecked == true;
        var resources = Application.Current.Resources;
        resources["Ink"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.DarkTheme ? "#EDF4F8" : "#172B3A"));
        resources["Surface"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.DarkTheme ? "#18242E" : "#F3F6F8"));
        resources["Panel"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.DarkTheme ? "#263846" : "#FFFFFF"));
        resources["ControlSurface"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.DarkTheme ? "#334C5D" : "#E3EEEF"));
    }
    private void PreviewTerminalClick(object sender, RoutedEventArgs e)
    {
        try { settings.WorkingDirectory = WorkingPath.Text; ApplyTerminalOptions(); var info = Processes.Terminal(settings, settings.ExpertMode && FullAccess.IsChecked == true); TerminalPreview.Text = "CODEX_HOME=" + settings.CodexHome + "\n" + Processes.QuotePs(info.FileName) + " " + string.Join(" ", info.ArgumentList.Select(Processes.QuotePs)); }
        catch { Error("Choose existing tool and project paths, and valid model/profile identifiers."); }
    }
    private void RecoveryNavigate(object sender, RoutedEventArgs e)
    {
        Navigation.SelectedIndex = 4;
        if (FindingsList.SelectedItem is HealthFinding { Recovery: { } recipe }) RecipeChoice.SelectedItem = recipe;
        else if (report?.Findings.FirstOrDefault(f => f.Recovery.HasValue)?.Recovery is { } first) RecipeChoice.SelectedItem = first;
    }
    private void PrepareRecoveryClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var recipe = (RecoveryRecipe)RecipeChoice.SelectedItem;
            var candidate = ReadSettings();
            if (recipe == RecoveryRecipe.WorkspacePermissions) candidate.UseMxcSandbox = true;
            recoveryPlan = recovery.Prepare(recipe, candidate);
            var finding = report?.Findings.FirstOrDefault(f => f.Recovery == recipe);
            RecoveryPreview.Text = "DIAGNOSIS\n" + (finding?.Explanation ?? "No matching failure in the latest check. Review this selection before proceeding.") + "\n\nPROPOSED ACTION\n" + recoveryPlan.Explanation + "\n\nEXACT SCOPE\n" + recoveryPlan.Preview;
            ApplyRecoveryButton.IsEnabled = true; RecoveryOutcome.Text = "Preview ready. No changes have been made.";
        }
        catch { recoveryPlan = null; ApplyRecoveryButton.IsEnabled = false; Error("Complete valid proposed paths in Settings before preparing recovery."); }
    }
    private async void ApplyRecoveryClick(object sender, RoutedEventArgs e)
    {
        if (recoveryPlan is not { } plan || refreshing || login.IsActive) return;
        if (plan.Recipe == RecoveryRecipe.CodexLogin) { LoginClick(sender, e); return; }
        if (plan.Recipe == RecoveryRecipe.GithubLogin) { GithubLoginClick(sender, e); return; }
        if (!Confirm(plan.Explanation + "\n\n" + plan.Preview + "\n\nAuthorize this change?")) return;
        ApplyRecoveryButton.IsEnabled = false;
        try
        {
            history.Add(DiagnosticCategory.Recovery, DiagnosticOutcome.Started);
            var result = await recovery.Execute(plan, true, lifetime.Token);
            history.Add(DiagnosticCategory.Recovery, result.Recovered ? DiagnosticOutcome.Completed : result.RolledBack ? DiagnosticOutcome.RolledBack : DiagnosticOutcome.Failed);
            RecoveryOutcome.Text = result.Explanation;
            if (result.Recovered) { settings = new SettingsStore(LocalData.Root).Load(); if (plan.Recipe == RecoveryRecipe.Startup) previousStartupFailed = false; FillSettings(); }
            await Refresh(false);
        }
        catch { Error("Recovery did not complete. Review the preserved settings and diagnostic status."); }
        finally { recoveryPlan = null; }
    }
    private async void RestoreSettingsClick(object sender, RoutedEventArgs e)
    {
        if (BackupChoice.SelectedItem is not string backup || login.IsActive || refreshing) return;
        if (!Confirm("Restore this current-user encrypted COG settings backup? Current settings will be backed up first. Codex credentials will not be changed.")) return;
        try { var store = new SettingsStore(LocalData.Root); store.Restore(backup, true, store.Fingerprint); settings = store.Load(); WorkingPath.Text = settings.WorkingDirectory; ModeChoice.SelectedIndex = settings.ExpertMode ? 1 : 0; ThemeChoice.IsChecked = settings.DarkTheme; FillSettings(); await Refresh(true); }
        catch { Error("This settings backup could not be restored. Existing data has been preserved."); }
    }
    private void BackupVaultClick(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Export an encrypted vault backup? It remains tied to this Windows account. Keep the backup private.")) return;
        var dialog = new SaveFileDialog { Filter = "Encrypted COG vault|*.dpapi", FileName = "COG-vault-backup.dpapi" };
        if (dialog.ShowDialog(this) != true) return;
        try { vault.Backup(dialog.FileName, true); StatusBar.Text = "Encrypted vault backup created."; }
        catch { Error("Backup was not created. Choose a new filename and verify the vault is accessible."); }
    }
    private void RestoreVaultClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Encrypted COG vault|*.dpapi" };
        if (dialog.ShowDialog(this) != true || !Confirm("Replace the COG vault with this backup after Windows verifies it can decrypt it? The previous encrypted vault will be retained locally.")) return;
        try { vault.Restore(dialog.FileName, true); HideSecret(); ClearClipboard(); LoadVault(); StatusBar.Text = "Vault restored. Previous encrypted vault retained."; }
        catch { Error("The backup is invalid or belongs to another Windows account. The existing vault was preserved."); }
    }
    private void UpdateHistory() => LogText.Text = string.Join("\n", history.Read().Select(x => $"{x.Timestamp:O} {x.Category} {x.Outcome}"));
    private string SafeReport() => history.Export(report?.Findings ?? []);
    private void ExportDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Sanitized JSON|*.json", FileName = "COG-diagnostics.json" };
        if (dialog.ShowDialog(this) == true) try { File.WriteAllText(dialog.FileName, SafeReport()); StatusBar.Text = "Sanitized diagnostic report exported."; } catch { Error("The report could not be written to that location."); }
    }
    private void CopyDiagnosticsClick(object sender, RoutedEventArgs e) { try { Clipboard.SetText(SafeReport()); StatusBar.Text = "Sanitized diagnostic report copied."; } catch { Error("The clipboard is busy."); } }
    private void ClearHistoryClick(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Clear COG diagnostic and activity history? Credentials and settings will be preserved.")) return;
        try { history.Clear(); foreach (var path in new[] { log.FilePath, log.FilePath + ".1" }) if (File.Exists(path)) File.Delete(path); UpdateHistory(); StatusBar.Text = "Diagnostic history cleared."; } catch { Error("History could not be cleared."); }
    }
    private async void GithubLoginClick(object sender, RoutedEventArgs e)
    {
        if (refreshing || login.IsActive) return;
        try
        {
            var status = await Github.Check(lifetime.Token);
            if (status.Authenticated) { StatusBar.Text = "GitHub is already connected. Existing authentication was preserved."; return; }
            var gh = Discovery.OnPath("gh.exe").FirstOrDefault();
            if (gh is null || !Browser.IsChromium(settings.BrowserPath) || !settings.UngoogledConfirmed || !File.Exists(settings.PowerShellPath)) { Error("Select PowerShell and Ungoogled Chromium first. GitHub CLI must already be installed."); return; }
            if (!Confirm(RecoveryEngine.Describe(RecoveryRecipe.GithubLogin) + "\n\ngh auth login --hostname github.com --web\nBrowser: " + settings.BrowserPath)) return;
            var info = Processes.StartInfo(settings.PowerShellPath, "-NoLogo", "-NoProfile", "-Command", "& " + Processes.QuotePs(gh) + " auth login --hostname github.com --web; Read-Host 'Press Enter to close'");
            info.CreateNoWindow = false; info.Environment["GH_BROWSER"] = "\"" + settings.BrowserPath + "\"";
            Process.Start(info)?.Dispose(); StatusBar.Text = "Complete GitHub authorization in the visible terminal, then click Verify GitHub status.";
        }
        catch { Error("GitHub login could not start. Your existing authentication was preserved."); }
    }
    private async void RepositoryClick(object sender, RoutedEventArgs e)
    {
        if (!Regex.IsMatch(RepoBox.Text, @"\A[a-zA-Z0-9_.-]+/[a-zA-Z0-9_.-]+\z")) { Error("Enter a repository as owner/name."); return; }
        var gh = Discovery.OnPath("gh.exe").FirstOrDefault(); if (gh is null) { Error("GitHub CLI is unavailable."); return; }
        RepositoryResult.Text = "Checking the selected GitHub repository…";
        var result = await Processes.Run(Processes.StartInfo(gh, "repo", "view", RepoBox.Text, "--json", "nameWithOwner", "--jq", ".nameWithOwner"), 10, lifetime.Token);
        RepositoryResult.Text = result.ExitCode == 0 && result.Output.Trim().Equals(RepoBox.Text, StringComparison.OrdinalIgnoreCase) ? "Repository connection verified." : "Repository could not be verified. Check its name, connection and account access.";
    }
    private void LearnClick(object sender, RoutedEventArgs e) => MessageBox.Show(this,
        "PowerShell is the Windows command environment that starts your development tools.\n\nCodex CLI is OpenAI's coding agent in your terminal. Choose a project folder, ask for a small task, then review its actions and changes.\n\nAuthentication confirms that you are authorized to use an account. Only authorize the current code shown in COG.\n\nGitHub stores source code and supports collaboration. A GitHub account is optional for local Codex tasks.\n\nGuardian checks your environment. Recovery explains a proposed change and waits for your approval. Encrypted COG settings backups support undo; Codex authentication stays with Codex.\n\nExpert Mode shows paths and command previews. Full access always requires a separate choice and confirmation.", "Learn about COG", MessageBoxButton.OK, MessageBoxImage.Information);
}
