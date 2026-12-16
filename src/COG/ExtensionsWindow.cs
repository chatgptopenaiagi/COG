using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Cog;

public partial class MainWindow
{
    private async void GitHubStatusClick(object sender,RoutedEventArgs e)
    {
        GithubText.Text="Checking the active GitHub CLI account…";
        try
        {
            github=await Task.Run(()=>Github.Check(lifetime.Token));
            GithubText.Text=$"Git {github.GitVersion}    •    GitHub CLI {github.GhVersion}\n{github.Account}";
        }
        catch{GithubText.Text="GitHub check unavailable. Confirm your connection and try again.";}
    }
    private async void GithubLoginClick(object sender,RoutedEventArgs e)
    {
        try
        {
            var status=await Task.Run(()=>Github.Check(lifetime.Token));
            if(status.Authenticated){GithubText.Text="GitHub is already connected. Existing authentication was preserved.";return;}
            var gh=await Task.Run(()=>LauncherIdentity.Known(ToolId.GitHub));
            if(gh==null || !Browser.CanStandardLogin(settings)){Error("GitHub web login requires GitHub CLI and a Windows default browser.");return;}
            if(!Confirm("Authorize GitHub CLI browser sign-in?\n\ngh auth login --hostname github.com --web\n\nComplete authorization in the visible terminal."))return;
            var info=Processes.StartInfo(gh,"auth","login","--hostname","github.com","--web");
            info.CreateNoWindow=false;info.WorkingDirectory=Environment.SystemDirectory;
            if(Browser.Supported(settings.BrowserPath))info.Environment["GH_BROWSER"]="\""+settings.BrowserPath+"\"";
            await Task.Run(()=>Process.Start(info)?.Dispose());
            GithubText.Text="Finish the official GitHub authorization, then verify the active account.";
        }
        catch{Error("GitHub login could not start.");}
    }
    private async void RepositoryClick(object sender,RoutedEventArgs e)
    {
        string repo=RepoBox.Text.Trim();
        if(!Regex.IsMatch(repo,@"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9_.-]{1,100}\z")){Error("Enter a repository as owner/name.");return;}
        var gh=await Task.Run(()=>LauncherIdentity.Known(ToolId.GitHub));
        if(gh==null){Error("GitHub CLI is not on PATH.");return;}
        RepositoryResult.Text="Checking GitHub…";
        try
        {
            var result=await Task.Run(()=>Processes.Run(Processes.StartInfo(gh,"repo","view",repo,"--json","nameWithOwner","--jq",".nameWithOwner"),12,lifetime.Token));
            RepositoryResult.Text=result.ExitCode==0 && result.Output.Trim().Equals(repo,StringComparison.OrdinalIgnoreCase)?
                "Repository access verified.":"Cannot verify this repository. Check the name, account and connection.";
        }
        catch{RepositoryResult.Text="Repository check unavailable.";}
    }
    private async void ExtensionsClick(object sender,RoutedEventArgs e)
    {
        var category=(string)((Button)sender).Tag;
        var copy=settings.Snapshot();copy.WorkingDirectory=ProjectPath;
        var support=caps;
        ExtensionText.Text="Checking…";
        try
        {
            var items=await Task.Run(async ()=>
            {
                if(category=="skills")return Extensions.LocalSkills(copy);
                if(support==null || !support.Has(category+(category=="features"?" list":" json")))return [];
                string[] args=category=="features"?["features","list"]:[category,"list","--json"];
                var result=await Processes.Run(Processes.Codex(LauncherIdentity.CheckedSelection(copy),false,args),12,lifetime.Token,1_048_576,false);
                if(result.ExitCode!=0)throw new InvalidOperationException();
                return Extensions.Parse(category,result.Output);
            }).WaitAsync(TimeSpan.FromSeconds(15));
            ExtensionText.Text=items.Length==0?"No entries reported for this selection.":string.Join("\n",items);
        }
        catch{ExtensionText.Text="Could not verify the listing. Check availability in Codex.";}
    }
}
