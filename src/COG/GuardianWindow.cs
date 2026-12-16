using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Cog;

public partial class MainWindow
{
    private readonly GuardianEngine guardian=new();
    private GuardianReport? report;
    private WorkspacePermission permission;
    private GithubStatus? github;
    private InfrastructureReport? infrastructure;
    private void ApplyMonitor()
    {
        monitor.Stop();
        if(settings.MonitorEnabled && !closing)
        {
            monitor.Interval=TimeSpan.FromSeconds(Math.Clamp(settings.PollSeconds,30,3600));monitor.Start();
        }
    }
    private async Task MonitorOnce()
    {
        int sequence=revision;
        var copy=settings.Snapshot();
        var previous=cli;
        if(previous==null || !await Task.Run(()=>Discovery.ValidFile(previous.Path)))
            await CheckCli(true,sequence);
        else
        {
            try
            {
                var response=await Task.Run(()=>Processes.Run(Processes.Codex(
                    LauncherIdentity.CheckedSelection(Discovery.ProbeSettings(copy,previous.Path)),false,"--version"),5,lifetime.Token));
                if(sequence!=revision || closing)return;
                if(CapabilityEngine.VersionOf(response)!=previous.Version)await CheckCli(true,sequence);
            }
            catch(InvalidOperationException) when(!closing && sequence==revision){await CheckCli(true,sequence);}
            catch {if(!closing)StatusBar.Text="Could not check the current Codex version.";}
        }
        if(sequence!=revision || closing)return;
        var tasks=new List<Task>{CheckGuardian(),CheckHome(),CheckAuth()};
        foreach(var key in new[]{Instrument.Git,Instrument.GitHub,Instrument.Node,Instrument.Npm})
            if(instruments.TryGetValue(key,out var row) && !File.Exists(row.Path))tasks.Add(CheckUtility(key));
        if(infrastructure!=null)tasks.Add(CheckInfrastructure());
        await Task.WhenAll(tasks);
    }
    private async Task CheckGuardian()
    {
        if(guardian.IsRunning || closing)return;
        var snapshot=settings.Snapshot();
        snapshot.WorkingDirectory=ProjectPath;
        var support=caps;var account=github;
        var watch=Stopwatch.StartNew();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        UiMetric.Text=$"{watch.ElapsedMilliseconds} ms dispatch";
        await Check(Instrument.Guardian,22,async token=>
        {
            var resources=ResourceMonitor.Sample(snapshot.WorkingDirectory,token);
            var findings=await guardian.Check(snapshot,LocalData.Root,previousStartupFailed,token,support,account,permission);
            return (Resources:await resources,Report:findings);
        },result=>
        {
            var sample=result.Resources;report=result.Report;
            CpuMetric.Text=sample.CpuText;RamMetric.Text=sample.MemoryText;GpuMetric.Text=sample.Gpu;
            VramMetric.Text=sample.Vram;DiskMetric.Text=sample.DiskText;
            ResourceState.Text=sample.Summary;
            MonitoringText.Text=(settings.MonitorEnabled?$"Checking every {settings.PollSeconds} seconds while COG is open.":"Manual checks only.")+
                $"   {sample.Adapter}   •   {sample.Checked.ToLocalTime():T}\n"+(sample.Processes.Length==0?"No Codex processes observed.":CodexProcesses.Summary(sample.Processes));
            FindingsList.ItemsSource=report.Findings;
            EnvironmentText.Text=report.TechnicalDetails;
            RenderProcesses(sample.Processes);
            bool degraded=report.Findings.Any(f=>f.Status==HealthStatus.NeedsAttention);
            try{history.Add(DiagnosticCategory.System,degraded?DiagnosticOutcome.NeedsAttention:DiagnosticOutcome.Ready);}catch{}
            return (degraded?InstrumentState.DEGRADED:InstrumentState.AVAILABLE,degraded?"Review individual findings":sample.Summary);
        });
    }
    private async void GuardianClick(object sender,RoutedEventArgs e)=>await CheckGuardian();
    private async void InspectClick(object sender,RoutedEventArgs e)
    {
        if(caps?.Has("sandbox probe")!=true || !Confirm("Ask Codex to render its local workspace-write context? The CLI may load project instructions. COG keeps only the permission result."))return;
        try
        {
            var selected=settings.Snapshot();selected.WorkingDirectory=ProjectPath;
            permission=await Task.Run(()=>WorkspacePermissions.Inspect(LauncherIdentity.CheckedSelection(selected),lifetime.Token));
            await CheckGuardian();
        }
        catch{Error("The selected CLI could not report its workspace context.");}
    }
    private async Task CheckInfrastructure()
    {
        RegistryText.Text="Checking local paths, package versions and registry fingerprints…";
        string home=settings.CodexHome;
        await Check(Instrument.Infrastructure,30,token=>Infrastructure.Inspect(home,token),result=>
        {
            infrastructure=result;RenderInstruments();
            RegistryText.Text="Android   "+result.Android.Note+"\nUniversal   "+result.Universal.Note;
            return (result.Android.State==InstrumentState.DEGRADED || result.Universal.State==InstrumentState.DEGRADED?
                InstrumentState.DEGRADED:InstrumentState.AVAILABLE,"Read-only tool inventory");
        });
        if(readiness[Instrument.Infrastructure].State is InstrumentState.FAILED or InstrumentState.CANCELLED)
            RegistryText.Text=readiness[Instrument.Infrastructure].Detail;
    }
    private sealed record ToolView(InstrumentRow Row,System.Windows.Media.Brush Brush)
    {
        public string Name=>Row.Name;
        public string Version=>Row.Version;
        public InstrumentState State=>Row.State;
        public string Architecture=>Row.Architecture;
        public string Time=>Row.Time;
        public string Detail=>Row.Detail;
    }
    private void RenderInstruments()
    {
        var selected=(ToolsList.SelectedItem as ToolView)?.Name;
        var rows=instruments.Values.ToList();
        InstrumentRow Core(string name,Installation? installed,Instrument key) => new(name,installed?.Version??"—",installed?.Path??"",
            installed==null?readiness[key].State:InstrumentState.AVAILABLE,installed?.Source??"Retry detection",
            installed==null?"—":Path.GetExtension(installed.Path).ToLowerInvariant() is ".ps1" or ".cmd" or ".js"?"Script":"Windows",
            installed?.Detail??"Not verified",readiness[key].CheckedAt);
        rows.Add(Core("Codex CLI",cli,Instrument.Codex));rows.Add(Core("PowerShell",shell,Instrument.PowerShell));
        rows.AddRange(systemTools);
        if(shellChoices.FirstOrDefault(c=>c.Channel==Distribution.WindowsPowerShell) is {} legacy)
            rows.Add(new("Windows PowerShell",legacy.Version,legacy.Path,InstrumentState.AVAILABLE,"Windows system directory",
                "Windows","Legacy host. Distinct from PowerShell 7.",readiness[Instrument.PowerShell].CheckedAt));
        if(infrastructure!=null)rows.AddRange(infrastructure.Rows);
        var views=rows.OrderBy(r=>r.Name).Select(r=>new ToolView(r,Paint(r.State==InstrumentState.AVAILABLE?"Accent":"Warn"))).ToArray();
        ToolsList.ItemsSource=views;
        ToolsList.SelectedItem=views.FirstOrDefault(r=>r.Name==selected);
    }
    private async void InfrastructureClick(object sender,RoutedEventArgs e)=>await CheckInfrastructure();
    private void ToolSelected(object sender,SelectionChangedEventArgs e)
    {
        if(ToolDetail==null)return;
        var row=(ToolsList.SelectedItem as ToolView)?.Row;
        ToolDetail.Text=row?.Detail??"Select a tool for its path, activation requirements and verification details.";
        VerifyTool.IsEnabled=row!=null;
    }
    private async void VerifyToolClick(object sender,RoutedEventArgs e)
    {
        if(ToolsList.SelectedItem is not ToolView view)return;
        switch(view.Name)
        {
            case "Codex CLI": await CheckCli(true,revision);break;
            case "PowerShell": await CheckShell();break;
            case "Windows PowerShell": await CheckShell();break;
            case "Windows Terminal" or "Command Prompt" or "Codex Desktop": await CheckTerminal();break;
            case "Git": await CheckUtility(Instrument.Git);break;
            case "GitHub CLI": await CheckUtility(Instrument.GitHub);break;
            case "Node.js": await CheckUtility(Instrument.Node);break;
            case "NPM": await CheckUtility(Instrument.Npm);break;
            default: await CheckInfrastructure();break;
        }
    }
    private void CopyToolPathClick(object sender,RoutedEventArgs e)
    {
        if(ToolsList.SelectedItem is ToolView view)Copy(view.Row.Path,"Tool path copied.");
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

}
