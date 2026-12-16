using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cog;

public sealed record AcpEndpoint(string Launcher,string? Node,string? Codex)
{
    public bool Script => Path.GetExtension(Launcher).ToLowerInvariant() is ".js" or ".mjs" or ".cjs";
    public string Command=>Script ? Node??throw new InvalidOperationException("The adapter needs Node.js.") : Launcher;
    public string[] Arguments=>Script?[Launcher]:[];
    internal ProcessStartInfo Start(string home,params string[] args)
    {
        if(!Discovery.ValidFile(Command) || !Discovery.ValidFile(Launcher))
            throw new InvalidOperationException("The adapter or its runtime is missing. Use Repair.");
        var info=Script?Processes.StartInfo(Command,[Launcher,..args]):Processes.Tool(Launcher,args);
        info.WorkingDirectory=home;
        ToolActivation.Minimal(info);
        ProbeEnvironment.Isolate(info,home);
        if(Discovery.ValidFile(Node))ProbeEnvironment.Prepend(info,Path.GetDirectoryName(Node!)!);
        if(!string.IsNullOrEmpty(Codex))
        {
            if(!Discovery.ValidFile(Codex) || Path.GetExtension(Codex).ToLowerInvariant() is not (".exe" or ".cmd"))
                throw new InvalidOperationException("CODEX_PATH needs a working executable or CMD launcher.");
            info.Environment["CODEX_PATH"]=Codex;
        }
        info.Environment["NO_BROWSER"]="1";
        return info;
    }
}
internal sealed class ProbeEnvironment : IDisposable
{
    readonly string parent;
    public string Home {get;}
    public ProbeEnvironment()
    {
        parent=Path.Combine(Path.GetTempPath(),"COG","setup-checks");
        Home=Path.Combine(parent,Guid.NewGuid().ToString("N"));
        InstallFiles.DirectorySafe(Home);
    }
    public static void Isolate(ProcessStartInfo info,string home)
    {
        foreach(string key in info.Environment.Keys.ToArray())
            if(key.StartsWith("CODEX_",StringComparison.OrdinalIgnoreCase) || key.StartsWith("OPENAI_",StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NPM_CONFIG_",StringComparison.OrdinalIgnoreCase) ||
                key.ToUpperInvariant() is "NODE_OPTIONS" or "NODE_PATH" or "NODE_AUTH_TOKEN" or "NPM_TOKEN" or "APP_SERVER_LOGS" or
                "DEFAULT_AUTH_REQUEST" or "MODEL_PROVIDER" or "INITIAL_AGENT_MODE" or "GITHUB_TOKEN" or "GH_TOKEN" or "RUST_LOG")
                info.Environment.Remove(key);
        info.Environment["CODEX_HOME"]=home;
        info.Environment["NODE_DISABLE_COMPILE_CACHE"]="1";
        info.Environment["NPM_CONFIG_USERCONFIG"]=Path.Combine(home,"empty-user.npmrc");
        info.Environment["NPM_CONFIG_GLOBALCONFIG"]=Path.Combine(home,"empty-global.npmrc");
        info.Environment["NPM_CONFIG_CACHE"]=Path.Combine(home,"npm-cache");
        info.Environment["NPM_CONFIG_UPDATE_NOTIFIER"]="false";
    }
    public static void Prepend(ProcessStartInfo info,params string[] paths)
    {
        var existing=info.Environment.TryGetValue("PATH",out var value)?value??"":"";
        info.Environment["PATH"]=string.Join(';',paths.Where(s=>s.Length>0).Concat(existing.Split(';')).Distinct(Discovery.Paths));
    }
    public void Dispose()
    {
        try{InstallFiles.DeleteOwned(parent,Home);}catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidDataException){}
    }
}
public sealed record AcpResult(string Version,int Protocol,string[] Capabilities,int AdapterPid,DateTimeOffset Checked)
{
    public string CodexVersion {get;init;}="";
    public string Summary => $"Codex ACP {Version}   •   protocol {Protocol}   •   probe PID {AdapterPid} (closed)\n"+
        (CodexVersion==""?"":$"Selected Codex CLI {CodexVersion} passed version and help checks.\n")+
        string.Join(", ",Capabilities)+"\nInitialized in a temporary Codex home. No sign-in or model turn.";
}

public static class AcpProtocol
{
    public static async Task<string> Version(AcpEndpoint endpoint,CancellationToken cancel)
    {
        using var sandbox=new ProbeEnvironment();
        var result=await Processes.Run((endpoint with{Codex=null}).Start(sandbox.Home,"--version"),10,cancel);
        cancel.ThrowIfCancellationRequested();
        var match=Regex.Match(result.Output,@"(?im)^\s*(?:@agentclientprotocol/)?codex-acp\s+v?(\d+\.\d+\.\d+(?:[-+][\w.+-]+)?)\s*$");
        if(result.ExitCode!=0 || !match.Success)throw new InvalidOperationException("Codex ACP could not start. Verify its Node.js runtime and package.");
        return Tools.Version(match.Groups[1].Value,true);
    }
    public static AcpResult Parse(JsonElement packet,string expected,int pid,int protocol)
    {
        if(!packet.TryGetProperty("result",out var result) || packet.GetProperty("jsonrpc").GetString()!="2.0" ||
            result.GetProperty("protocolVersion").GetInt32()!=protocol)
            throw new InvalidDataException("ACP did not negotiate the requested protocol.");
        var agent=result.GetProperty(protocol==1?"agentInfo":"info");
        if(agent.GetProperty("name").GetString() is not (ReleaseCatalog.Adapter or "codex-acp") ||
            agent.GetProperty("version").GetString()!=expected)throw new InvalidDataException("Unexpected adapter identity or version.");
        var caps=result.GetProperty(protocol==1?"agentCapabilities":"capabilities");
        if(caps.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("The adapter did not advertise capabilities.");
        var names=new List<string>();
        foreach(var c in caps.EnumerateObject())
        {
            if(c.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.Object))continue;
            if(c.Name is "auth" or "providers" or "quota" or "loadSession" or "promptCapabilities" or "mcpCapabilities")names.Add(c.Name);
            if(c.Name is "session" or "sessionCapabilities" && c.Value.ValueKind==JsonValueKind.Object)
                foreach(var s in c.Value.EnumerateObject())
                    if(s.Name is "prompt" or "resume" or "list" or "close" or "fork" or "options" or "title" or "additionalDirectories" &&
                       s.Value.ValueKind is JsonValueKind.Object or JsonValueKind.True)names.Add("session/"+s.Name);
        }
        return new(expected,protocol,[..names],pid,DateTimeOffset.UtcNow);
    }
    public static async Task<AcpResult> Test(AcpEndpoint endpoint,CancellationToken cancel,int protocol=1,
        InstallIndex? index=null,string? approvedCliDigest=null,string? requiredCodexRange=null)
    {
        if(protocol is not (1 or 2))throw new ArgumentOutOfRangeException(nameof(protocol));
        using var sandbox=new ProbeEnvironment();
        using var pin=endpoint.Codex is {} file?File.OpenRead(file):null;
        string selected="";
        if(endpoint.Codex is {} path)
        {
            if(Path.GetExtension(path).ToLowerInvariant() is not (".exe" or ".cmd") ||
                Discovery.Classify(path,"ACP") is not {} candidate)
                throw new InvalidOperationException("Select an executable or CMD launcher for CODEX_PATH.");
            // An explicit choice permits one test of those exact bytes. It never
            // overrides the identity of a file in a managed installation.
            if(approvedCliDigest!=null && approvedCliDigest!=LauncherIdentity.Digest(path))
                throw new InvalidOperationException("The selected Codex program changed. Select it again.");
            if(!LauncherIdentity.CanProbe(ToolId.Codex,path,index))
            {
                if(approvedCliDigest==null)
                    throw new InvalidOperationException("Review the selected Codex program in Codex ACP before starting this adapter.");
                LauncherIdentity.ReviewFile(new InstallStore().Load(),ToolId.Codex,path,approvedCliDigest,false);
            }
            var settings=new Settings{CodexHome=sandbox.Home,WorkingDirectory=sandbox.Home,LauncherNode=endpoint.Node};
            var check=await Discovery.Verify(candidate,settings,cancel,firstRun:true);
            if(!check.Install.Eligible)throw new InvalidOperationException("Check the Codex program selected for ACP. "+check.Install.Detail+".");
            selected=check.Install.Version;
            if(requiredCodexRange!=null && !Tools.Satisfies(selected,requiredCodexRange))
                throw new InvalidOperationException("The shared Codex version changed. Repair ACP to select a compatible dependency.");
        }
        var version=await Version(endpoint,cancel);
        var info=endpoint.Start(sandbox.Home);
        info.RedirectStandardError=info.RedirectStandardInput=info.RedirectStandardOutput=true;
        info.StandardOutputEncoding=info.StandardInputEncoding=new UTF8Encoding(false);
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        var token=limit.Token;
        using var process=Process.Start(info)??throw new InvalidOperationException("ACP launch failed.");
        using var children=new ProcessLifetime(process);
        var drain=process.StandardError.BaseStream.CopyToAsync(Stream.Null,token);
        try
        {
            var client=new {name="cog",title="COG",version="3.0.0"};
            object parameters=protocol==1 ? new {protocolVersion=1,clientCapabilities=new {},clientInfo=client}
                : new {protocolVersion=2,capabilities=new {},info=client};
            var request=new {jsonrpc="2.0",id=1,method="initialize",@params=parameters};
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request).AsMemory(),token);
            var reader=new SessionInventory.ProtocolReader(process.StandardOutput);
            for(int i=0;i<32;i++)
            {
                using var packet=JsonDocument.Parse(await reader.Line(token));
                var root=packet.RootElement;
                if(root.TryGetProperty("id",out var id) && id.ValueKind==JsonValueKind.Number && id.TryGetInt32(out int n) && n==1)
                    return Parse(root,version,process.Id,protocol) with{CodexVersion=selected};
            }
            throw new InvalidDataException("The adapter did not acknowledge initialization.");
        }
        catch(OperationCanceledException) when(!cancel.IsCancellationRequested)
        { throw new TimeoutException("ACP initialization timed out. Check Node.js and the selected Codex dependency."); }
        catch(Exception ex) when(ex is IOException or JsonException or KeyNotFoundException)
        { throw new InvalidDataException("ACP and its Codex App Server could not initialize. Check the dependency selection."); }
        finally
        {
            try{process.StandardInput.Close();await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(2));}catch{}
            await limit.CancelAsync();
            _=drain.ContinueWith(t=>_=t.Exception,TaskContinuationOptions.OnlyOnFaulted);
        }
    }
}
