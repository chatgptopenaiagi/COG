using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cog;

public sealed record ModelChoice(string Name,string[] Efforts);
public sealed record CapabilitySet(string Path, string Version, string Identity, DateTimeOffset VerifiedAt,
    string[] Options, string[] Commands, string[] Sandboxes, string[] Approvals, string[] Interfaces, ModelChoice[] Models)
{
    public bool Option(string value) => Options.Contains(value,StringComparer.Ordinal);
    public bool Command(string value) => Commands.Contains(value,StringComparer.Ordinal);
    public bool Has(string value) => Interfaces.Contains(value,StringComparer.Ordinal);
    public string Summary() =>
        $"Codex CLI {Version}   •   {VerifiedAt.ToLocalTime():g}\n{Path}\n" +
        $"Commands   {string.Join(", ",Commands)}\nOptions   {string.Join(", ",Options)}\n" +
        $"Verified interfaces   {string.Join(", ",Interfaces)}\n" +
        $"Sandbox   {string.Join(", ",Sandboxes)}\nApproval   {string.Join(", ",Approvals)}\n" +
        $"Bundled model entries   {Models.Length}\n" +
        string.Join("\n", new[]{"--model","--profile","--cd","--ask-for-approval","--sandbox","--no-alt-screen"}
            .Where(s=>!Option(s)).Select(s=>s+" is absent from the selected CLI help. Its control is unavailable.")) +
        (Has("legacy-config") ? "\nThis CLI marks --config deprecated. Only verified legacy keys are used." : "");
}

public sealed class CapabilityEngine(string root)
{
    private static readonly Regex VersionLine = new(@"(?im)^\s*codex(?:-cli|\s+cli)\s+v?(\d+\.\d+\.\d+(?:[-+][\w.+-]+)?)\s*$");
    private static readonly Regex OptionLine = new(@"(?m)^[ \t]*(?:-[\w],\s+)?(?<name>--[a-z][a-z0-9-]*)(?=[ \t\r\n=]|$)");
    private static readonly Regex CommandLine = new(@"(?m)^[ \t]{1,6}(?<name>[a-z][a-z0-9-]*)(?:[ \t]{2,}|[ \t]*\r?$)");
    public static string? VersionOf(CommandResult result) => !result.TimedOut && result.ExitCode==0 && VersionLine.Match(result.Output) is {Success:true} m ? m.Groups[1].Value : null;
    public static bool Usage(string text) => Regex.IsMatch(text,@"(?im)^[ \t]*Usage:\s+codex(?:\.exe)?(?:[ \t]|$)");
    public static string[] Flags(string help) => OptionLine.Matches(help).Select(m=>m.Groups["name"].Value).Distinct().ToArray();
    public static string[] Commands(string help)
    {
        var section=Regex.Match(help,@"(?ims)^Commands:[ \t]*\r?\n(.*?)(?=^\S|\z)").Groups[1].Value;
        return CommandLine.Matches(section).Select(m=>m.Groups["name"].Value).Distinct().ToArray();
    }
    static string[] Choices(string help,string flag,string[] documented)
    {
        var lines=OptionLine.Matches(help);
        for(int i=0;i<lines.Count;i++)
        {
            if (lines[i].Groups["name"].Value!=flag) continue;
            var section=help[lines[i].Index..(i+1<lines.Count?lines[i+1].Index:help.Length)];
            int values=section.IndexOf("possible values:",StringComparison.OrdinalIgnoreCase);
            if (values<0) return [];
            var tokens=Regex.Matches(section[(values+16)..],@"(?m)(?:^\s*-\s+|(?<!\S)|,)([a-z][a-z-]+)(?=,|\]|:|\s*$)").Select(m=>m.Groups[1].Value);
            return documented.Intersect(tokens).ToArray();
        }
        return [];
    }
    public static CapabilitySet Parse(string path,string version,string identity,string help)
    {
        if (!Usage(help)) throw new InvalidDataException("Expected Codex help.");
        var flags=Flags(help);
        return new(path,version,identity,DateTimeOffset.UtcNow,flags,Commands(help),
            Choices(help,"--sandbox",["read-only","workspace-write","danger-full-access"]),
            Choices(help,"--ask-for-approval",["on-request","never","untrusted","on-failure"]),
            flags.Contains("--config") && help.Contains("Deprecated. Override a legacy configuration key",StringComparison.OrdinalIgnoreCase) ? ["legacy-config"] : [],[]);
    }
    public static string Identity(Installation install,string help,string? selectedNode=null)
    {
        var input=new StringBuilder("COG3.4\n").AppendLine(install.Path).AppendLine(install.Version).AppendLine(help);
        void Stamp(string path)
        {
            var f=new FileInfo(path);
            if(!f.Exists) { input.AppendLine("missing"); return; }
            input.Append(f.FullName).Append('|').Append(f.Length).Append('|').Append(f.LastWriteTimeUtc.Ticks);
            if(f.Length<=4_000_000 && !Discovery.IsAlias(path))
                input.Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
        }
        Stamp(install.Path);
        if(install.Channel==Distribution.Standalone && install.Package.Length>0)
        {
            input.AppendLine(install.Package);
            Stamp(Path.Combine(install.Package,"codex-package.json"));
        }
        if(install.Channel==Distribution.Npm && install.Package.Length>0)
        {
            Stamp(install.Package);
            if(Discovery.Package(install.Package) is {} package) Stamp(package.Bin);
            if((selectedNode??Discovery.NodePath()) is {} node) Stamp(node);
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input.ToString())));
    }
    string Cache(string path) => Path.Combine(root,"capabilities",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())))+".dpapi");
    public CapabilitySet? Cached(Installation install,string identity)
    {
        try
        {
            string file=Cache(install.Path);
            if(!File.Exists(file) || new FileInfo(file).Length>256_000) return null;
            var value=JsonSerializer.Deserialize<CapabilitySet>(Dpapi.Unprotect(File.ReadAllBytes(file)));
            return value !=null && value.Path==install.Path && value.Version==install.Version && value.Identity==identity &&
                value.VerifiedAt<=DateTimeOffset.UtcNow && value.VerifiedAt>DateTimeOffset.UtcNow.AddHours(-12) ? value : null;
        }
        catch {return null;}
    }
    public static ModelChoice[] Models(string json)
    {
        try
        {
            using var doc=JsonDocument.Parse(json);
            var results = new List<ModelChoice>();
            foreach(var entry in doc.RootElement.GetProperty("models").EnumerateArray().Take(256))
            {
                if(!entry.TryGetProperty("slug",out var slug) || slug.GetString() is not {} id || !LaunchPlan.Identifier(id,true)) continue;
                if(entry.TryGetProperty("visibility",out var visible) && visible.GetString()!="list") continue;
                string[] levels=entry.TryGetProperty("supported_reasoning_levels",out var values)
                    ? values.EnumerateArray().Select(e=>e.GetProperty("effort").GetString()??"").Where(s=>LaunchPlan.Identifier(s)).Distinct().ToArray() : [];
                results.Add(new(id,levels));
            }
            return results.ToArray();
        }
        catch {return [];}
    }
    public async Task<CapabilitySet> Inspect(Settings selected, Installation install,string help,bool force,CancellationToken token)
    {
        var probe=Discovery.ProbeSettings(selected,install.Path);
        var identity=Identity(install,help,selected.LauncherNode);
        if(!force && Cached(install,identity) is {} cached) return cached;
        var basic=Parse(install.Path,install.Version,identity,help);
        using var limit=new SemaphoreSlim(3);
        async Task<string> Sub(params string[] args)
        {
            if(!basic.Command(args[0])) return "";
            await limit.WaitAsync(token);
            try
            {
                var response=await Processes.Run(Processes.Codex(probe,false,[..args,"--help"]),4,token);
                return response.ExitCode==0 && response.Output.Contains("Usage: codex "+string.Join(" ",args)+" ",StringComparison.OrdinalIgnoreCase) ? response.Output : "";
            }
            catch(OperationCanceledException){throw;}
            catch{return "";}
            finally {limit.Release();}
        }
        string[] names=["login","logout","debug","app-server","sandbox","resume","fork","update","exec","features","mcp","plugin","review"];
        var details=names.ToDictionary(n=>n,n=>Sub(n));
        await Task.WhenAll(details.Values);
        string Info(string n)=>details[n].Result;
        bool Offers(string n,string flag)=>Flags(Info(n)).Contains(flag);
        bool Subcommand(string n,string sub)=>Commands(Info(n)).Contains(sub);
        var available=basic.Interfaces.ToList();
        void Add(string name,bool value){if(value)available.Add(name);}
        foreach(var name in names) Add(name,Info(name).Length>0);
        Add("login status",Subcommand("login","status") && (await Sub("login","status")).Length>0);
        Add("logout",Info("logout").Length>0);
        Add("device login",Offers("login","--device-auth"));
        Add("key via stdin",Offers("login","--with-api-key"));
        bool stdio=Offers("app-server","--listen") && Info("app-server").Contains("stdio://");
        Add("app-server stdio",stdio);
        // Verify the exact method, scope and non-repair filter before requesting
        // history. A stdio transport alone does not establish protocol support.
        Add("thread/list",stdio && Subcommand("app-server","generate-json-schema") &&
            Flags(await Sub("app-server","generate-json-schema")).Contains("--out") &&
            await SessionInventory.VerifyProtocol(probe,token));
        var v=Discovery.ParseVersion(install.Version);
        bool testedLegacy=v>=new Version(0,169,0) && v<=new Version(0,178,0);
        string prompt=Subcommand("debug","prompt-input")?await Sub("debug","prompt-input"):"";
        Add("prompt preview",prompt.Contains("[PROMPT]") && prompt.Contains("JSON"));
        Add("sandbox probe",testedLegacy && Offers("sandbox","--include-managed-config") && Offers("sandbox","--permission-profile") &&
            Offers("sandbox","--cd") && basic.Option("--config") && Flags(prompt).Contains("--config"));
        foreach(var name in new[]{"resume","fork"})
        {
            Add(name+" id",Info(name).Contains("[SESSION_ID]"));
            Add(name+" --last",Offers(name,"--last"));
            foreach(var flag in Flags(Info(name)).Intersect(basic.Options)) Add(name+" "+flag,true);
        }
        foreach(var name in new[]{"features","mcp","plugin"}) Add(name+" list",Subcommand(name,"list"));
        foreach(var name in new[]{"mcp","plugin"}) Add(name+" json",Subcommand(name,"list") && Flags(await Sub(name,"list")).Contains("--json"));
        ModelChoice[] models=[];
        if(basic.Option("--model") && Subcommand("debug","models") && Flags(await Sub("debug","models")).Contains("--bundled"))
        {
            var result=await Processes.Run(Processes.Codex(probe,false,"debug","models","--bundled"),6,token,4_194_304,false);
            if(result.ExitCode==0) models=Models(result.Output);
        }
        // --config is deprecated. Do not invent a dedicated --reasoning flag.
        Add("reasoning",basic.Option("--config") && models.Any(m=>m.Efforts.Length>0) &&
            (testedLegacy || Info("exec").Contains("model_reasoning_effort")));
        Add("credential store override",testedLegacy && basic.Option("--config"));
        var resultSet=basic with {Interfaces=available.ToArray(),Models=models,VerifiedAt=DateTimeOffset.UtcNow};
        token.ThrowIfCancellationRequested();
        try
        {
            string file=Cache(install.Path);
            LocalData.SecureDirectory(Path.GetDirectoryName(file)!);
            LocalData.AtomicWrite(file,Dpapi.Protect(JsonSerializer.SerializeToUtf8Bytes(resultSet)));
        }
        catch { /* A read-only profile must still be able to launch Codex. */ }
        return resultSet;
    }
}
