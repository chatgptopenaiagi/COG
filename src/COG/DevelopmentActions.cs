using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Cog;

public partial class DevelopmentCenter
{
    string? editingProfile;
    void RenderRecipe()
    {
        var items=DevelopmentResolver.Resolve(state,SelectedRecipe.Requires);
        RecipeSummary.Text=string.Join("\n",items.Select(r=>r.Label+
            (!r.Satisfied?"\n    "+r.Decision:expert && r.Tool!=null?"\n    "+r.Tool.Path:"")));
        if(ActivationText.Text.Length==0)ActivationText.Text="No development selection applied in this window.";
    }
    void RecipeChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!initialized || updating)return;
        RenderRecipe();RecipeEditor.Visibility=Visibility.Collapsed;
    }
    void EditProfileClick(object sender,RoutedEventArgs e)
    {
        string action=(string)((Button)sender).Tag;
        var source=SelectedRecipe;
        editingProfile=action=="edit" && state.Profiles.Contains(source)?source.Id:null;
        RecipeName.Text=action=="create"?"":source.Name+(editingProfile==null?" copy":"");
        RecipeNeeds.Text=action=="create"?string.Join("\n",Picked.Select(r=>r.Id+(r.Version!=""?" "+r.Version.Split(['+','-'])[0]:"")).Distinct()):source.Editable;
        RecipeTerminal.SelectedIndex=source.Terminal==null?0:(int)source.Terminal+1;
        RecipeProject.IsChecked=source.Project!="" && source.Project==Host.DevelopmentFolder;
        RecipeScrollback.IsChecked=source.NoAltScreen;RecipeWorkloads.IsChecked=source.VerifyWorkloads;
        RecipeEditor.Visibility=Visibility.Visible;RecipeName.Focus();RecipeEditor.BringIntoView();
        Say(editingProfile!=null?"Editing your saved profile.":"Saving creates a new local profile.");
    }
    void AddProfileToolClick(object sender,RoutedEventArgs e)
    {
        if(RecipeTool.SelectedItem is not string label)return;
        string id=label.Split(' ')[0];
        if(!EnvironmentRecipe.Parse(RecipeNeeds.Text).Any(t=>t.Id==id))
            RecipeNeeds.Text=(RecipeNeeds.Text.Trim()+"\n"+id).Trim();
    }
    void CancelProfileClick(object sender,RoutedEventArgs e)=>RecipeEditor.Visibility=Visibility.Collapsed;
    async void SaveProfileClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        var recipe=new EnvironmentRecipe(editingProfile??Guid.NewGuid().ToString("N"),RecipeName.Text.Trim(),
            EnvironmentRecipe.Parse(RecipeNeeds.Text),RecipeProject.IsChecked==true?Host.DevelopmentFolder:"",
            RecipeTerminal.SelectedIndex<=0?null:(HostMode)(RecipeTerminal.SelectedIndex-1),RecipeScrollback.IsChecked==true,RecipeWorkloads.IsChecked==true);
        await StoreProfile(recipe,token);
    });
    async Task StoreProfile(EnvironmentRecipe recipe,CancellationToken cancel)
    {
        recipe.Validate();
        if(EnvironmentRecipe.BuiltIns.Concat(state.Profiles).Any(s=>s.Id!=recipe.Id && s.Name.Equals(recipe.Name,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Choose a different profile name.");
        state.Profiles.RemoveAll(p=>p.Id==recipe.Id);state.Profiles.Add(recipe);
        await Save("Saved a development profile",cancel);
        RecipeEditor.Visibility=Visibility.Collapsed;RecipeList.SelectedItem=Goal.SelectedItem=recipe;
        Say("Development profile saved locally.");
    }
    async Task Save(string reason,CancellationToken token)
    {
        await Task.Run(()=>registry.Save(state,reason),token);Render();
    }
    async void ExportProfileClick(object sender,RoutedEventArgs e)
    {
        var dialog=new SaveFileDialog {Filter="Portable tool requirements|*.json",FileName="COG-profile.json"};
        if(dialog.ShowDialog(Host)!=true)return;
        var recipe=SelectedRecipe;
        await Run(async token=>
        {
            await Task.Run(()=>LocalData.AtomicWrite(dialog.FileName,recipe.Export()),token);
            Say("Requirements exported. Local paths and profile names were omitted.");
        });
    }
    async void ImportProfileClick(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog{Filter="Portable tool requirements|*.json"};
        if(dialog.ShowDialog(Host)!=true)return;
        await Run(async token=>
        {
            var profile=await Task.Run(()=>EnvironmentRecipe.Import(dialog.FileName,"Imported profile "+(state.Profiles.Count+1)),token);
            var results=DevelopmentResolver.Resolve(state,profile.Requires);
            Review("Import profile",string.Join("\n",results.Select(r=>r.Label)),"Save requirements",ct=>StoreProfile(profile,ct));
        });
    }
    async void UseProfileClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        var profile=SelectedRecipe;
        if(profile.Project!="" && Host.DevelopmentFolder!=profile.Project)
        {
            if(!Host.Ask("Use this profile's local project?\n\n"+profile.Project))return;
            Host.DevelopmentFolder=profile.Project;
        }
        var resolutions=DevelopmentResolver.Resolve(state,profile.Requires);
        if(resolutions.Any(r=>!r.Satisfied && !r.Requirement.Optional)){Offer(resolutions,PlanAction.Install);return;}
        await Activate(DevelopmentResolver.Choose(resolutions,profile),(string)((Button)sender).Tag,token);
    });
    void VerifyProfileClick(object sender,RoutedEventArgs e)
    {
        var profile=SelectedRecipe;
        OfferTests(DevelopmentResolver.Resolve(state,profile.Requires).Where(r=>r.Satisfied).Select(r=>r.Tool!).ToArray(),profile.VerifyWorkloads);
    }
    async void ActivateClick(object sender,RoutedEventArgs e)=>await Run(async token=>
        await Activate(new(Picked.Select(t=>t.Key).ToArray()),(string)((Button)sender).Tag,token));
    async Task<DevelopmentTool?> Authorized(DevelopmentTool tool,CancellationToken token)
    {
        if(tool.ActiveAllowed)return tool;
        if(!tool.Available || tool.Fingerprint.Length!=64)return null;
        if(!Host.Ask("Verify this installation source before continuing. Approve this exact file for COG checks and activation?\n\n"+
            tool.Name+"    "+tool.Version+"\n"+tool.Source+"\n"+tool.Path+"\nSHA-256    "+tool.Fingerprint+
            "\n\nApproval applies to this file hash. Scripts can run other tools from the same package."))return null;
        var approved=await Task.Run(()=>DevelopmentIdentity.Approve(tool,token),token);
        int index=state.Instruments.FindIndex(r=>r.Key==tool.Key);
        if(index<0)throw new InvalidOperationException("Selection changed. Recheck the tool.");
        state.Instruments[index]=approved;
        await Save("Approved file identity for "+tool.Name,token);
        return approved;
    }
    internal void ShowActivation(string value)=>ActivationText.Text=value;
    async Task Activate(ActivationChoice choice,string mode,CancellationToken token)
    {
        string projectRoot=Host.DevelopmentFolder;
        var items=choice.Keys.Select(key=>state.Find(key)).OfType<DevelopmentTool>().Where(ToolActivation.ShouldSelect).ToArray();
        if(items.Length==0){Say("Select an executable tool. Metadata and project scripts are excluded.",true);return;}
        foreach(var item in items)
            if(await Authorized(item,token)==null){Say("Activation cancelled. Review the selected tool's identity.",true);return;}
        choice=choice with {Keys=items.Select(i=>i.Key).ToArray()};
        Say("Checking executable fingerprints and preparing the child environment…");
        var scope=await Task.Run(()=>new ToolActivation(state).Resolve(choice,token),token);
        if(mode=="test")
        {
            string[] results=await Task.Run(()=>scope.Test(token),token);
            Details.Text=string.Join("\n",results)+"\n\n"+scope.Summary;
            Say("A fresh process tested the selected environment.");return;
        }
        if(projectRoot!=Host.DevelopmentFolder)throw new InvalidOperationException("The selected directory changed. Activate again.");
        var binding=mode=="terminal"?null:await Host.BindDevelopmentScope(scope,token);
        if(projectRoot!=Host.DevelopmentFolder)throw new InvalidOperationException("The selected directory changed. Activate again.");
        if(mode=="project" && (!Path.IsPathFullyQualified(projectRoot)|| !Directory.Exists(projectRoot)))
            throw new InvalidOperationException("Choose an existing project before saving a project selection.");
        if(mode is "project" or "default")
        {
            if(!Host.Ask("Remember this tool selection in COG "+(mode=="project"?"for "+projectRoot:"for projects without a selection")+
                "?\n\n"+string.Join("\n",items.Select(t=>t.Name+"   "+t.Version))+"\n\nThe global Windows environment will stay unchanged."))return;
            if(mode=="default")state.Default=choice;else state.Projects[Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot))]=choice;
            await Save("Stored "+mode+" activation",token);
            if(mode=="default" && DevelopmentResolver.Saved(state,projectRoot)!=choice)
            {
                Say("Default saved. The current project's own selection takes priority.");
                return;
            }
        }
        if(mode=="terminal")
        {
            await Host.DevelopmentTerminal(scope,choice.Terminal);
            Say("Opened a terminal with the selected tools.");return;
        }
        Host.SetDevelopmentScope(scope,choice,binding,mode=="project"?projectRoot:"",mode is not ("project" or "default"));
        Say("Activated for launches from this COG window. Existing processes are unchanged.");
        if(mode=="codex")Host.DevelopmentCodex();
    }
    async void ClearActivationClick(object sender,RoutedEventArgs e)=>await Run(async token=>
    {
        string mode=(string)((Button)sender).Tag;
        if(mode!="session")
        {
            if(!Host.Ask("Remove the saved "+mode+" selection from COG? No installed software will change."))return;
            if(mode=="project")state.Projects.Remove(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Host.DevelopmentFolder)));
            else state.Default=null;
            await Save("Removed "+mode+" selection",token);
        }
        Host.ClearDevelopmentScope();ActivationText.Text="No development selection applied in this window.";
        Say("Cleared the selected environment. Active processes are unchanged.");
    });
    void LabChanged(object sender,SelectionChangedEventArgs e){if(initialized)RenderLab();}
    DevelopmentTool[] Scope()=>(LabScope.SelectedIndex switch
    {
        1=>Picked,
        2=>project?.Resolve(state).Where(r=>r.Satisfied).Select(r=>r.Tool!).ToArray()??[],
        3=>VerificationLab.StandardWorkloads.Select(id=>state.Select(id)).OfType<DevelopmentTool>().ToArray(),
        _=>DevelopmentResolver.Resolve(state,Current.Requires).Where(r=>r.Satisfied).Select(r=>r.Tool!).ToArray()
    }).DistinctBy(t=>t.Key).ToArray();
    void RenderLab()
    {
        var choices=Scope();
        RustAndroid.Visibility=choices.Any(t=>t.Id=="rustc")?Visibility.Visible:Visibility.Collapsed;
        int workloads=choices.Count(r=>r.Definition.Test!=Workload.None);
        LabSummary.Text=choices.Length==0?"No matching tools yet. Discover tools or analyze your project first.":
            string.Join(", ",choices.Select(t=>t.Name))+"\n"+workloads+" functional "+(workloads==1?"workload":"workloads")+" available.";
    }
    void ValidateClick(object sender,RoutedEventArgs e)=>OfferTests(Scope(),false);
    void BuildClick(object sender,RoutedEventArgs e)=>OfferTests(Scope(),true,RustAndroid.IsChecked==true);
    void VerifyClick(object sender,RoutedEventArgs e)=>OfferTests(Picked,true);
    void AllHistoryClick(object sender,RoutedEventArgs e)=>Results.Text=DevelopmentReports.History(state.Evidence);
    void OfferTests(DevelopmentTool[] selection,bool functional,bool cross=false)
    {
        var candidates=selection.Where(t=>t.Available && (t.Definition.CanProbe || functional && t.Definition.Test!=Workload.None)).ToArray();
        if(candidates.Length==0){Say("This selection has no applicable tests. Try another scope or review missing dependencies.",true);return;}
        string summary="Run only these checks in new temporary folders. Some compiler tests take several minutes. "+
            "SDK tools may use local caches. Execution of an unconfirmed file needs a separate identity review.\n\n"+
            string.Join("\n",candidates.Select(t=>t.Name+"   "+t.Version+"   •   "+(functional?t.Definition.Verification:"Diagnostic")+
                "\n"+t.Path));
        cross=cross && functional && candidates.Any(t=>t.Id=="rustc");
        if(cross)summary+="\n\nRust will also use the verified Android NDK to compile libraries for installed Android targets. "+
            "COG checks the architecture and export table of each file. No device or download is required.";
        long revision=state.Revision;
        Review("Review verification",summary,"Run checks",async token=>
        {
            if(revision!=state.Revision || Host.SetupBusy)throw new InvalidOperationException("The environment changed or setup is still active. Review the selection again.");
            await Verify(candidates,functional,token,cross);
        });
    }
    async Task Verify(DevelopmentTool[] items,bool functional,CancellationToken token,bool cross)
    {
        ShowTab(4);Results.Clear();
        int count=0,passed=0;
        var progress=new Progress<string>(message=>{if(Busy)Say(message);});
        ScanProgress.IsIndeterminate=false;ScanProgress.Maximum=items.Length;ScanProgress.Value=0;
        foreach(var item in items)
        {
            token.ThrowIfCancellationRequested();
            var allowed=await Authorized(item,token);
            if(allowed==null){Results.AppendText("Skipped    "+item.Name+"\n");ScanProgress.Value=++count;continue;}
            var evidence=await new VerificationLab(state){IncludeRustAndroid=cross}.Verify(allowed,functional,progress,token);
            registry.ApplyEvidence(state,evidence);
            await Task.Run(()=>registry.Save(state,"Verified "+item.Name+" • "+evidence.Condition),token);
            if(evidence.Condition==ToolCondition.Verified)passed++;
            Results.AppendText($"{item.Name}    {evidence.Condition}    •    {evidence.Level}\n{evidence.Outcome}\n\n");
            if(evidence.Targets.Length>0)Results.AppendText("Targets    "+string.Join(", ",evidence.Targets)+"\n\n");
            Results.ScrollToEnd();ScanProgress.Value=++count;
        }
        Render();Say($"Checks passed   {passed} of {count}. Open command history for results and exit codes.",count!=passed);
    }
}
