using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Cog;

public partial class DevelopmentCenter
{
    GuidanceEdit? guidancePreview;
    string? importBackup;
    string? importStamp;
    long importRevision;
    string InstructionDirectory=>InstructionTarget.SelectedIndex==1?Host.SetupSettings().CodexHome:Host.DevelopmentFolder;
    void GuidanceChanged(object sender,RoutedEventArgs e)
    {
        if(initialized)InvalidateGuidance();
    }
    void InvalidateGuidance()
    {
        guidancePreview=null;ApplyInstructions.IsEnabled=TestGuidance.IsEnabled=false;
        InstructionText.Text="Preview a section to see the file and exact changes.";
    }
    internal void RefreshGuidance()
    {
        TestGuidance.IsEnabled=guidancePreview!=null && Host.DevelopmentCapabilities?.Has("prompt preview")==true;
        ApplyInstructions.IsEnabled=guidancePreview?.Changes==true;
    }
    async void PreviewGuidanceClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        var items=InstructionTools.SelectedIndex switch
        {
            1=>Picked,
            2=>state.Instruments.Where(t=>t.Condition==ToolCondition.Verified).ToArray(),
            _=>DevelopmentResolver.Resolve(state,Current.Requires).Where(r=>r.Satisfied).Select(r=>r.Tool!).ToArray()
        };
        bool activation=InstructionActivation.IsChecked==true,diagnostics=InstructionDiagnostics.IsChecked==true;
        string folder=InstructionDirectory;
        string[] ids=items.Where(t=>t.Available).Select(t=>t.Id).ToArray();
        var preview=await Task.Run(()=>guidance.Preview(folder,ids,activation,diagnostics),token);
        if(InstructionDirectory!=folder || InstructionActivation.IsChecked!=activation || InstructionDiagnostics.IsChecked!=diagnostics)return;
        guidancePreview=preview;InstructionText.Text=preview.Summary;RefreshGuidance();
        Say(preview.Changes?"Review the exact destination and instructions before applying.":"This section is already up to date.");
    });
    async void TestGuidanceClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        if(guidancePreview is not {} preview || Host.DevelopmentCapabilities is not {} capabilities)return;
        bool global=InstructionTarget.SelectedIndex==1;
        var settings=Host.SetupSettings();
        Say("Checking instruction discovery with a temporary Codex home…");
        bool valid=await Task.Run(()=>InfrastructureGuidance.Verify(LauncherIdentity.CheckedSelection(settings),capabilities,preview,global,token),token);
        Say(valid?"A fresh CLI loaded the generated section once in isolation. No model request. Local overrides may differ.":
            "The isolated CLI could not confirm instruction discovery. No file was changed.",!valid);
    });
    async void ApplyGuidanceClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        if(guidancePreview is not {Changes:true} preview || !Host.Ask("Apply this reviewed section to\n"+preview.FileName+"?\nThe previous managed section will be backed up."))return;
        if(!string.Equals(preview.FileName,Path.Combine(Path.GetFullPath(InstructionDirectory),"AGENTS.md"),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The selected directory changed. Preview again.");
        bool applied=await Task.Run(()=>guidance.Apply(preview),token);
        InvalidateGuidance();Say(applied?"Managed instructions saved. New Codex sessions can read them.":"Already up to date.");
    });
    async void RestoreGuidanceClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        string folder=InstructionDirectory;
        var restore=await Task.Run(()=>guidance.RestorePreview(folder),token);
        Review("Restore managed instructions",restore.FileName+"\n\n"+(restore.OldSection==""?"Remove only the section inserted by COG.":restore.OldSection),
            "Restore section",async ct=>
            {
                await Task.Run(()=>guidance.Restore(restore),ct);InvalidateGuidance();Say("The previous COG section was restored. Other edits were kept.");
            });
    });
    EngineeringTable Report()
    {
        var rows=OnlyFiltered.IsChecked==true?Records.Items.OfType<ItemRow>().Select(r=>r.Item).ToArray():state.Instruments.ToArray();
        return DevelopmentReports.Create(state,rows,hardware,ReportKind.SelectedIndex==0,project?.Resolve(state)??DevelopmentResolver.Resolve(state,Current.Requires));
    }
    bool ReportApproved()=>ReportKind.SelectedIndex==0 || Host.Ask("Include local installation paths in a private engineering report?\nKeep this file private.");
    async void ExportReportClick(object sender,RoutedEventArgs e)
    {
        var dialog=new SaveFileDialog { Filter="PDF report|*.pdf|HTML report|*.html|Markdown report|*.md|JSON report|*.json|CSV matrix|*.csv|Text report|*.txt",
            FileName=ReportKind.SelectedIndex==0?"COG-capabilities":"COG-private-capabilities",AddExtension=true };
        if(dialog.ShowDialog(Host)!=true || !ReportApproved())return;
        await Run(async token=>
        {
            Say("Writing engineering report…");
            var report=Report();
            string path=dialog.FileName;
            await Task.Run(()=>
            {
                string ext=Path.GetExtension(path).ToLowerInvariant();
                if(ext==".pdf")ReportPages.Pdf(report,path,token);
                else LocalData.AtomicWrite(path,Encoding.UTF8.GetBytes(report.Render(ext)));
            },token);
            Say($"Exported {report.Rows.Length} records. Report {report.Id:D}");
        });
    }
    void PrintClick(object sender,RoutedEventArgs e)
    {
        if(!ReportApproved())return;
        try{ReportPages.Print(Report());}
        catch{Say("Windows printing is unavailable. Use Export to save the PDF locally.",true);}
    }
    async void ProvidersClick(object sender,RoutedEventArgs e)
    {
        var dialog=new SaveFileDialog { Filter="HTML|*.html|Markdown|*.md|CSV|*.csv|JSON|*.json",FileName="COG-providers",AddExtension=true };
        if(dialog.ShowDialog(Host)!=true)return;
        await Run(async token=>
        {
            await Task.Run(()=>LocalData.AtomicWrite(dialog.FileName,Encoding.UTF8.GetBytes(
                DevelopmentReports.Providers().Render(Path.GetExtension(dialog.FileName)))),token);
            Say("Provider support matrix saved.");
        });
    }
    async void RefreshCopies()
    {
        try
        {
            string? before=(Copies.SelectedItem as CopyRow)?.Path;
            var options=await Task.Run(()=>registry.Copies().Select(p=>new CopyRow(File.GetLastWriteTime(p).ToString("G")+"   •   "+Path.GetFileNameWithoutExtension(p)[^8..],p)).ToArray());
            Copies.ItemsSource=options;Copies.SelectedItem=options.FirstOrDefault(c=>c.Path==before)??options.FirstOrDefault();
        }
        catch{Say("Could not read development backups.",true);}
    }
    async void SaveBackupClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        if(!loaded)state=await Task.Run(registry.Load,token);
        if(state.Revision==0)await Save("Created the local inventory",token);
        await Save("Created a manual backup",token);
        RefreshCopies();Say("Saved a protected snapshot and SHA-256 integrity record for this account.");
    });
    async void ExportRecordsClick(object sender,RoutedEventArgs e)
    {
        var entries=Picked;
        if(entries.Length==0){Say("Select records on the Tools page first.");return;}
        var dialog=new SaveFileDialog { Filter="Private tool registry|*.json",FileName="COG-private-tools.json"};
        if(dialog.ShowDialog(Host)!=true || !Host.Ask($"Export {entries.Length} selected records with private installation paths and local verification details?"))return;
        await Run(async token=>
        {
            await Task.Run(()=>LocalData.AtomicWrite(dialog.FileName,registry.Export(entries)),token);
            Say("Selected inventory records exported. Imports must be verified again.");
        });
    }
    void ShowImport(DevelopmentTool[] items,string? backup,string? stamp=null)
    {
        importBackup=backup;importRevision=state.Revision;importStamp=stamp;
        ImportItems.ItemsSource=items.Select(i=>new ItemRow(i,ColorOf("Ink"))).ToArray();
        ImportItems.Visibility=ImportActions.Visibility=Show(items.Length>0);
    }
    async void ImportRecordsClick(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog{Filter="Instrument registries|*.json"};
        if(dialog.ShowDialog(Host)!=true)return;
        await Run(async token=>
        {
            var entries=await Task.Run(()=>DevelopmentRegistry.ReadExchange(dialog.FileName),token);
            ShowImport(entries,null);
            Say("Select the locations to import. Existing records stay in place. No program is launched.");
        });
    }
    async void BackupPreviewClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        if(Copies.SelectedItem is not CopyRow choice){Say("Create a registry backup first.");return;}
        var saved=await Task.Run(()=>registry.Preview(choice.Path),token);
        string stamp=DevelopmentRegistry.Fingerprint(saved);
        ShowImport(saved.Instruments.ToArray(),choice.Path,stamp);
        string? damaged=await Task.Run(registry.DamagedFingerprint,token);
        if(damaged!=null)
        {
            Review("Recover an unreadable inventory",
                $"The active development inventory cannot be read. The selected, verified backup contains {saved.Instruments.Count} locations and {saved.Profiles.Count} custom profiles. "+
                "COG will keep the unreadable file and recover these locations, settings and history. Recheck tools before using them.",
                "Recover inventory",async ct=>
                {
                    await Task.Run(()=>registry.RecoverDamaged(choice.Path,damaged,stamp),ct);
                    state=await Task.Run(registry.Load,ct);loaded=true;Host.ClearDevelopmentScope();
                    ShowImport([],null);Render();Say("Recovered from the selected backup. Discover tools to validate the locations.");
                });
            return;
        }
        Say($"SHA-256 verified. {saved.Instruments.Count} records, {saved.Profiles.Count} custom profiles, {saved.Projects.Count} project selections.");
    });
    async void SettingsRestoreClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        if(Copies.SelectedItem is not CopyRow choice){Say("Create a registry backup first.");return;}
        var saved=await Task.Run(()=>registry.Preview(choice.Path),token);
        var revision=state.Revision;
        string text=$"Restore {saved.Profiles.Count} custom profiles and {saved.Projects.Count} saved projects from {choice.Name}?\n"+
            "Current profile and activation choices will be replaced. All tool and test records remain in place.";
        Review("Restore profiles and activation",text,"Restore reviewed settings",async ct=>
        {
            await Task.Run(()=>registry.Restore(choice.Path,revision,[],true,DevelopmentRegistry.Fingerprint(saved)),ct);
            state=await Task.Run(registry.Load,ct);Host.ClearDevelopmentScope();Render();Say("Saved activation choices restored.");
        });
    });
    void ChooseAllClick(object sender,RoutedEventArgs e)=>ImportItems.SelectAll();
    async void RestoreRecordsClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        var entries=ImportItems.SelectedItems.OfType<ItemRow>().Select(r=>r.Item).ToArray();
        if(entries.Length==0){Say("Select a record first.");return;}
        if(!Host.Ask("Restore "+entries.Length+" selected records? No program will run. Recheck their identities before activation."))return;
        if(state.Revision!=importRevision)throw new InvalidOperationException("The inventory changed. Preview the selection again.");
        if(importBackup is {} backup)
        {
            await Task.Run(()=>registry.Restore(backup,importRevision,entries.Select(t=>t.Key).ToArray(),false,importStamp),token);
            state=await Task.Run(registry.Load,token);Render();
        }
        else
        {
            state.Instruments.AddRange(entries.Where(i=>state.Find(i.Key)==null));
            await Save("Imported tool locations",token);
        }
        ShowImport([],null);Say("Locations restored. Discover tools to validate them on this computer.");
    });
}
