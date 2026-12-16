using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cog;

public sealed record OfficialRelease(string Version, DateTimeOffset Published, string Notes)
{
    public string Url => "https://github.com/openai/codex/releases/tag/rust-v"+Version;
    public bool NewerThan(string installed) => Discovery.ParseVersion(Version)>Discovery.ParseVersion(installed);
}
public sealed record UpdateChoice(string Command,string Explanation,string Program,bool Supported);
public static class Updates
{
    static readonly HttpClient Client=new(new HttpClientHandler {AllowAutoRedirect=false}) { Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=1_048_576 };
    const string OfficialApi="https://api.github.com/repos/openai/codex/releases/latest";
    public static async Task<OfficialRelease> Check(CancellationToken token,HttpClient? transport=null)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,OfficialApi);
        request.Headers.UserAgent.ParseAdd("COG-Windows/3.0");
        using var response=await (transport??Client).SendAsync(request,token);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(token));
    }
    public static OfficialRelease Parse(string json)
    {
        using var doc=JsonDocument.Parse(json); var data=doc.RootElement;
        var tag=data.GetProperty("tag_name").GetString()??"";
        if(data.GetProperty("draft").GetBoolean() || data.GetProperty("prerelease").GetBoolean() ||
            !Regex.IsMatch(tag,@"\Arust-v\d{1,5}\.\d{1,5}\.\d{1,5}\z"))
            throw new InvalidDataException("A stable official release was not returned.");
        string notes=data.GetProperty("body").GetString()??"";
        return new(tag[6..],data.GetProperty("published_at").GetDateTimeOffset(),notes[..Math.Min(notes.Length,32_768)]);
    }
    public static async Task<UpdateChoice> Channel(Installation install,CapabilitySet capabilities,CancellationToken cancel)
    {
        var unavailable=new UpdateChoice("","The installer could not be tied to a supported updater. Use the original installation channel.","",false);
        if(!install.Eligible || install.Path!=capabilities.Path || install.Version!=capabilities.Version) return unavailable;
        if(install.Channel==Distribution.Standalone && Directory.Exists(install.Package) && capabilities.Has("update"))
            return new("& "+Processes.QuotePs(install.Path)+" update","Standalone installation. The official Codex updater controls installation.",install.Path,true);
        if(install.Channel!=Distribution.Npm || Discovery.NpmPath() is not {} npm) return unavailable;
        var prefix=await Discovery.Query(npm,cancel,"prefix","-g");
        var root=await Discovery.Query(npm,cancel,"root","-g");
        if(!prefix.Any(p=>Path.IsPathFullyQualified(p) && Discovery.Paths.Equals(Path.Combine(p,"node_modules","@openai","codex","package.json"),install.Package)) ||
           !root.Any(p=>Path.IsPathFullyQualified(p) && Discovery.Paths.Equals(Path.Combine(p,"@openai","codex","package.json"),install.Package)) ||
           Discovery.Package(install.Package)?.Version!=install.Version) return unavailable;
        return new("& "+Processes.QuotePs(npm)+" install -g @openai/codex@latest",
            "The global npm prefix and @openai/codex manifest match the selected installation.",npm,true);
    }
    public static bool Busy(IEnumerable<CodexProcess> active,Installation install)
    {
        foreach(var process in active)
        {
            if(process.Role==ProcessRole.Desktop) continue;
            // Hosts and services can keep files pinned. Unknown CLI roles are
            // deliberately included. Never attempt to stop another process.
            if(process.Role is ProcessRole.Cli or ProcessRole.Unclassified or ProcessRole.AppServer or
                ProcessRole.AcpAdapter or ProcessRole.ExecServer || process.Image==null) return true;
            string root=install.Channel==Distribution.Standalone ? install.Package :
                Path.GetDirectoryName(install.Package.Length>0?install.Package:install.Path)!;
            if(process.Image.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
    public static async Task<ProcessStartInfo> Prepare(Settings settings,Installation install,CapabilitySet capabilities,OfficialRelease release,UpdateChoice preview,bool authorized,CancellationToken token)
    {
        if(!authorized || !preview.Supported || !release.NewerThan(install.Version) || settings.CodexPath!=install.Path)
            throw new InvalidOperationException("Request an update check and approve the proposed command.");
        var candidate=Discovery.Classify(install.Path,"Update") ?? throw new InvalidOperationException();
        var now=await Discovery.Verify(candidate,settings,token,automatic:true);
        if(!now.Install.Eligible || now.Install.Channel!=install.Channel || CapabilityEngine.Identity(now.Install,now.Help)!=capabilities.Identity ||
            await Channel(now.Install,capabilities,token)!=preview) throw new InvalidOperationException("Installation changed. Revalidate compatibility.");
        var info=install.Channel==Distribution.Npm
            ? Processes.Tool(preview.Program,["install","-g","@openai/codex@latest"])
            : Processes.Codex(settings,true,"update");
        info.WorkingDirectory=Environment.SystemDirectory;
        if(install.Channel==Distribution.Npm)
            Processes.PinNode(info,Path.GetDirectoryName(LauncherIdentity.WrapperNode(preview.Program))!);
        info.CreateNoWindow=false;
        if(install.Channel==Distribution.Standalone)
            foreach(var key in new[]{"CODEX_MANAGED_BY_NPM","CODEX_MANAGED_BY_BUN","CODEX_MANAGED_BY_PNPM","CODEX_MANAGED_BY_VITE_PLUS"})
                info.Environment.Remove(key);
        return info;
    }
    public static async Task<Process> Start(Settings settings,Installation install,CapabilitySet capabilities,OfficialRelease release,UpdateChoice preview,bool authorized,CancellationToken token)
    {
        var info=await Prepare(settings,install,capabilities,release,preview,authorized,token);
        token.ThrowIfCancellationRequested();
        if(Busy(CodexProcesses.Snapshot(),install)) throw new InvalidOperationException("Codex is running. Finish your sessions and check again.");
        return Process.Start(info) ?? throw new InvalidOperationException();
    }
}
