using System.Diagnostics;
using System.Windows;

namespace Cog;

public partial class MainWindow
{
    private CodexProcess[]? running;
    private OfficialRelease? release;
    private UpdateChoice? channel;
    private bool updateInProgress;
    private void RenderUpdate()
    {
        ChannelText.Text=channel?.Explanation ?? "Check for updates to verify the installation channel.";
        SupportText.Text=cli==null?"Awaiting a working Codex installation.":caps?.Identity.Length>0?
            $"Compatibility checked for {caps.Version}   •   {caps.Options.Length} options   •   {caps.Commands.Length} commands"+
            (release!=null && release.NewerThan(cli.Version)?". The new version will be checked separately.":""):
            "Basic launch verified. Additional capability checks are pending or unavailable.";
        bool supported=channel?.Supported==true && cli!=null;
        CopyUpdate.IsEnabled=supported;
        UpdateCommand.Visibility=ShowIf(supported);
        UpdateCommand.Text=channel?.Command??"";
        bool busy=running==null || cli==null || Updates.Busy(running,cli);
        bool newer=release!=null && cli!=null && release.NewerThan(cli.Version);
        RunUpdate.IsEnabled=supported && !busy && newer && !updateInProgress && !preparingLaunch;
        UpdateReason.Text=updateInProgress?"Update running. COG will revalidate after the updater exits.":
            busy && supported?"An update requires idle Codex files. Finish open sessions yourself, then check again. COG never stops them.":"";
    }
    private async Task CheckUpdates()
    {
        if(updateInProgress || cli is not {} install || caps is not {} support){LatestText.Text="Verify Codex before checking the release.";return;}
        channel=null;release=null;ReleaseBody.Clear();LatestText.Text="Checking the official stable release…";
        await Check(Instrument.Updates,22,async token=>
        {
            var update=await Updates.Channel(install,support,token);
            var published=await Updates.Check(token);
            return (update,published);
        },pair=>
        {
            if(cli?.Path!=install.Path || cli.Version!=install.Version)return (InstrumentState.DEGRADED,"CLI changed. Check again.");
            channel=pair.update;release=pair.published;
            LatestText.Text=$"Latest release   {release.Version}   •   {release.Published.UtcDateTime:yyyy-MM-dd} UTC   •   "+
                (release.NewerThan(install.Version)?"Update available":"No newer stable release");
            ReleaseBody.Text=release.Notes;
            return (InstrumentState.AVAILABLE,"Official stable "+release.Version);
        });
        if(readiness[Instrument.Updates].State!=InstrumentState.AVAILABLE)
            LatestText.Text="Could not verify an official release. Check connectivity and retry. Local launch remains available.";
        await RefreshProcesses();
    }
    private async void UpdateCheckClick(object sender,RoutedEventArgs e)=>await CheckUpdates();
    private void NotesClick(object sender,RoutedEventArgs e)
    {
        try{Process.Start(new ProcessStartInfo(release?.Url??"https://learn.chatgpt.com/docs/changelog"){UseShellExecute=true})?.Dispose();}
        catch{Error("Windows could not open the official release notes.");}
    }
    private void CopyUpdateClick(object sender,RoutedEventArgs e)
    {
        if(channel?.Supported==true)Copy(channel.Command,"Command copied. Run only after all users of the installation have exited.");
    }
    private async void UpdateClick(object sender,RoutedEventArgs e)
    {
        if(updateInProgress || !RunUpdate.IsEnabled || cli is not {} install || caps is not {} support || channel is not {} choice || release is not {} info)return;
        if(!Confirm("Authorize an update to the latest official stable Codex CLI?\n\n"+choice.Command+"\n\nThe updater may download a newer release than the last check. This changes your selected installation."))return;
        updateInProgress=true;RenderUpdate();TerminalButton.IsEnabled=false;
        try
        {
            var snapshot=settings.Snapshot();
            using var process=await Task.Run(()=>Updates.Start(snapshot,install,support,info,choice,true,lifetime.Token));
            await process.WaitForExitAsync(lifetime.Token);
            StatusBar.Text=process.ExitCode==0?"Updater exited. Verifying the installation.":"Updater did not report success. Rechecking.";
            await Refresh(true);
        }
        catch{Error("Update did not start or could not be verified. Check running processes and installation ownership.");}
        finally{updateInProgress=false;TerminalButton.IsEnabled=true;RenderUpdate();}
    }
}
