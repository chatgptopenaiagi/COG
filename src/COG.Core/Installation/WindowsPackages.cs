using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Cog;

public static class WindowsPackages
{
    public static bool MatchesRuntime(ToolId id,string published,string observed)
    {
        if(published.Length==0 || observed.Length==0)return false;
        if(published==observed)return true;
        // Temurin uses an MSI build number instead of the JDK's +build suffix.
        // Require an exact WinGet registration separately from this JDK check.
        if(id==ToolId.Java && Version.TryParse(published,out var msi) && Version.TryParse(observed,out var java))
            return msi.Build>=0 && msi.Major==java.Major && msi.Minor==java.Minor && msi.Build==java.Build;
        return false;
    }
    public static bool BlocksUpdate(ToolId id,IEnumerable<CodexProcess> active)=>id is ToolId.Codex or ToolId.Node &&
        active.Any(p=>p.Role is ProcessRole.Cli or ProcessRole.Unclassified or ProcessRole.AppServer or
            ProcessRole.AcpAdapter or ProcessRole.ExecServer);
    // Use the App Installer execution alias, not a command in the project directory.
    public static string? Manager
    {
        get
        {
            if(LocalData.PrivateTools)return null;
            string alias=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft","WindowsApps","winget.exe");
            return LauncherIdentity.Alias(alias,"winget.exe")?alias:null;
        }
    }
    static string ReadField(string text,string field) =>
        Regex.Match(text,@"(?m)^[ \t]*"+Regex.Escape(field)+@":[ \t]+([^\r\n]+)").Groups[1].Value.Trim();
    public static async Task<PackageRelease> Resolve(ToolId id,string requested,CancellationToken cancel)
    {
        string manager=Manager??throw new NotSupportedException("Windows App Installer is missing. This optional component needs WinGet.");
        string package=id.PackageId()??throw new NotSupportedException("No verified WinGet identifier for this product. Choose the private distribution.");
        var info=Processes.StartInfo(manager,"show","--id",package,"--exact","--source","winget","--disable-interactivity");
        info.WorkingDirectory=Environment.SystemDirectory;
        info.StandardOutputEncoding=Encoding.UTF8;
        if(requested!=""){info.ArgumentList.Add("--version");info.ArgumentList.Add(requested);}
        var response=await Processes.Run(info,25,cancel);
        cancel.ThrowIfCancellationRequested();
        string version=ReadField(response.Output,"Version");
        if(response.ExitCode!=0 || version=="" || !response.Output.Contains("["+package+"]",StringComparison.OrdinalIgnoreCase) ||
            requested!="" && requested!=version)throw new NotSupportedException("WinGet could not verify this version. Use the private channel if available. Localized WinGet output may require the publisher's installer.");
        var notes=ReadField(response.Output,"Release Notes Url");
        if(!notes.StartsWith("https://",StringComparison.Ordinal))notes="https://github.com/microsoft/winget-pkgs";
        DateTimeOffset? stamp=DateTimeOffset.TryParse(ReadField(response.Output,"Release Date"),out var date)?date:null;
        return new(id,Tools.Version(version),"WinGet",package,PackageFormat.WinGet,[],notes,stamp);
    }
    public static Task<bool> Owns(PackageRelease release,CancellationToken token)=>Registered(release,token,false);
    public static async Task<bool> Registered(PackageRelease release,CancellationToken token,bool matchVersion=true)
    {
        if(Manager is not {} exe)return false;
        var info=Processes.StartInfo(exe,"list","--id",release.PackageId,"--exact","--source","winget","--disable-interactivity");
        info.WorkingDirectory=Environment.SystemDirectory;
        var result=await Processes.Run(info,20,token);
        return result.ExitCode==0 && Regex.IsMatch(result.Output,@"(?m)\b"+Regex.Escape(release.PackageId)+@"\s+(?:<\s*)?"+(matchVersion?Regex.Escape(release.Version):@"[\d.]+")+@"(?:\s|$)");
    }
    public static async Task<int> Run(PlanEntry entry,bool update,CancellationToken token)
    {
        var release=entry.Release!;
        if(entry.Id.PackageId()!=release.PackageId || release.Format!=PackageFormat.WinGet || Manager is not {} manager)
            throw new InvalidOperationException("The selected package manager is unavailable.");
        if(update && !await Owns(release,token))
            throw new InvalidOperationException("WinGet registration changed. Refresh the selected installation before continuing.");
        if(entry.Id is ToolId.Codex or ToolId.Node && BlocksUpdate(entry.Id,await CodexProcesses.DetailedSnapshot(token)))
            throw new InvalidOperationException("A Codex session or adapter is active. The external change has been deferred.");
        var info=Processes.StartInfo(manager,update?"upgrade":"install","--id",release.PackageId,
            "--exact","--version",Tools.Version(release.Version),"--source","winget");
        return await Handoff(info,token);
    }
    public static async Task<int> Handoff(ProcessStartInfo info,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        info.WorkingDirectory=Environment.SystemDirectory;
        info.CreateNoWindow=false;
        // The supplier owns any elevation, license and progress dialogs. Never kill a system installer.
        using var process=Process.Start(info)??throw new InvalidOperationException("Could not start the selected installer.");
        await process.WaitForExitAsync(CancellationToken.None);
        return process.ExitCode;
    }
}
