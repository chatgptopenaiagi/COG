using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Cog;

public sealed record SessionInfo(string Id,string Directory,DateTimeOffset? Created,DateTimeOffset? Updated,string Version,string State,string Source="Unknown")
{
    public string Folder => Path.GetFileName(Directory.TrimEnd('\\','/'));
    public string Age => Updated is {} last ? last.ToLocalTime().ToString("g") : "Unknown";
    public string Summary => $"{Id}\n{Directory}\nCreated   {Created?.ToLocalTime():g}     Updated   {Age}\nSource   {Source}     CLI   {Version}     Server state   {State}";
}
public sealed record SessionPage(SessionInfo[] Sessions,string? Next);
public static class SessionInventory
{
    static readonly string[] Sources=["cli","vscode","exec","appServer"];
    public static bool SupportsProtocol(JsonElement methods, JsonElement parameters)
    {
        if(!methods.TryGetProperty("oneOf",out var alternatives) ||
            !alternatives.EnumerateArray().Any(option=>option.TryGetProperty("properties",out var fields) &&
                fields.TryGetProperty("method",out var method) && method.TryGetProperty("enum",out var list) &&
                list.EnumerateArray().Any(name=>name.GetString()=="thread/list")))return false;
        if(!parameters.TryGetProperty("properties",out var properties) ||
           !new[]{"limit","cursor","archived","useStateDbOnly","currentAccountOnly","sourceKinds","modelProviders"}
              .All(key=>properties.TryGetProperty(key,out _)))return false;
        var kinds=parameters.GetProperty("definitions").GetProperty("ThreadSourceKind").GetProperty("enum");
        return Sources.All(name=>kinds.EnumerateArray().Any(item=>item.GetString()==name));
    }

    public static async Task<bool> VerifyProtocol(Settings probe,CancellationToken token)
    {
        DirectoryInfo? scratch=null;
        try
        {
            scratch=Directory.CreateTempSubdirectory("COG-protocol-");
            var command=Processes.Codex(probe,false,"app-server","generate-json-schema","--out",scratch.FullName);
            if((await Processes.Run(command,7,token,0,false)).ExitCode!=0)return false;
            JsonDocument Schema(string file)
            {
                var target=new FileInfo(Path.Combine(scratch.FullName,file));
                if(target.Length>4_194_304 || target.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                   target.Directory!.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException();
                using var input=target.OpenRead();
                return JsonDocument.Parse(input);
            }
            using var methods=Schema("ClientRequest.json");
            using var parameters=Schema(Path.Combine("v2","ThreadListParams.json"));
            return SupportsProtocol(methods.RootElement,parameters.RootElement);
        }
        catch(OperationCanceledException){throw;}
        catch{return false;}
        finally
        {
            // Only generated JSON documents under this invocation's new folder.
            if(scratch!=null)try
            {
                foreach(var directory in scratch.GetDirectories().Where(d=>d.Name is "v1" or "v2").Append(scratch))
                {
                    if(directory.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                    foreach(var file in directory.EnumerateFiles("*.json").Take(2500))
                        if(!file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                           !file.Name.Equals("auth.json",StringComparison.OrdinalIgnoreCase))file.Delete();
                    if(!directory.EnumerateFileSystemInfos().Any())directory.Delete();
                }
            }
            catch(IOException){} catch(UnauthorizedAccessException){}
        }
    }

    // Do not access rollout files, indices or SQLite. Thread/list may include
    // previews. Discard these and all non-allowlisted fields immediately.
    public static SessionPage Parse(JsonElement result)
    {
        static string Read(JsonElement e,string key) =>
            e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.String ? v.GetString()??"" : "";
        static DateTimeOffset? Time(JsonElement e,string key)
        {
            if(e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.Number &&
                v.TryGetInt64(out long n) && n is >0 and <253402300800) return DateTimeOffset.FromUnixTimeSeconds(n);
            return null;
        }
        var records = new List<SessionInfo>();
        foreach(var thread in result.GetProperty("data").EnumerateArray().Take(100))
        {
            string id=Read(thread,"id");
            if(!Guid.TryParseExact(id,"D",out _)) continue;
            string cwd=Read(thread,"cwd"), version=Read(thread,"cliVersion");
            string status=thread.TryGetProperty("status",out var state) && state.ValueKind==JsonValueKind.Object ? Read(state,"type") : "";
            string label=status switch {"notLoaded"=>"Unloaded here","idle"=>"Idle","active"=>"Active here","systemError"=>"Error",_=>"Unknown"};
            string source=Read(thread,"source") switch {"cli"=>"CLI","exec"=>"Exec","vscode"=>"Editor","appServer"=>"App server",_=>"Unknown"};
            records.Add(new(id,Path.IsPathFullyQualified(cwd) && !cwd.Any(char.IsControl) ? cwd : "",
                Time(thread,"createdAt"),Time(thread,"updatedAt"),
                System.Text.RegularExpressions.Regex.IsMatch(version,@"^\d+\.\d+\.\d+(?:[-+][\w.+-]+)?$") ? version : "Unknown",label,source));
        }
        string cursor=Read(result,"nextCursor");
        return new([..records],cursor.Length is >0 and <4096 ? cursor : null);
    }

    public static async Task<SessionPage> List(Settings settings,CapabilitySet capabilities,string? cursor,CancellationToken cancel)
    {
        if(!capabilities.Has("thread/list") || !Discovery.Paths.Equals(settings.CodexPath,capabilities.Path))
            throw new InvalidOperationException("Use the official session picker.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(15)); var token=timeout.Token;
        var probe=Discovery.ProbeSettings(settings,settings.CodexPath);
        var info=Processes.Codex(probe,false,"app-server","--listen","stdio://");
        info.RedirectStandardError=info.RedirectStandardInput=info.RedirectStandardOutput=true;
        info.StandardOutputEncoding=info.StandardInputEncoding=new UTF8Encoding(false);
        using var process=Process.Start(info) ?? throw new InvalidOperationException();
        using var children=new ProcessLifetime(process);
        var drain=process.StandardError.BaseStream.CopyToAsync(Stream.Null,token);
        async Task Send(object packet) => await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(packet).AsMemory(),token);
        var lines=new ProtocolReader(process.StandardOutput);
        async Task<JsonDocument> Receive(int id)
        {
            for(int i=0;i<256;i++)
            {
                string line=await lines.Line(token);
                var doc=JsonDocument.Parse(line);
                var root=doc.RootElement;
                if(root.TryGetProperty("id",out var response) && response.ValueKind==JsonValueKind.Number && response.TryGetInt32(out int n) && n==id)
                {
                    if(root.TryGetProperty("result",out _)) return doc;
                    doc.Dispose(); throw new InvalidDataException("This server cannot list saved chats.");
                }
                doc.Dispose();
            }
            throw new InvalidDataException("Session listing unavailable.");
        }
        try
        {
            await Send(new {method="initialize",id=1,@params=new {
                clientInfo=new { name="cog_windows",title="COG",version="3.0.0" },
                capabilities=new {experimentalApi=false} }});
            using var handshake=await Receive(1);
            await Send(new {method="initialized"});
            await Send(new {method="thread/list",id=2,@params=new {
                limit=40, cursor=string.IsNullOrEmpty(cursor) ? null : cursor, archived=false,
                sourceKinds=Sources, modelProviders=Array.Empty<string>(),
                useStateDbOnly=true, currentAccountOnly=true }});
            using var reply=await Receive(2);
            return Parse(reply.RootElement.GetProperty("result"));
        }
        finally
        {
            try {process.StandardInput.Close(); await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(2));}
            catch { /* The private job owns only this short-lived read client. */ }
            await timeout.CancelAsync();
            _=drain.ContinueWith(t=>_=t.Exception,TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    internal sealed class ProtocolReader(StreamReader reader)
    {
        readonly char[] buffer=new char[8192];
        int offset,end;
        public async Task<string> Line(CancellationToken token)
        {
            var line=new StringBuilder();
            while(line.Length<4_194_304)
            {
                if(offset==end)
                {
                    offset=0; end=await reader.ReadAsync(buffer.AsMemory(),token);
                    if(end==0) throw new EndOfStreamException();
                }
                int sep=Array.IndexOf(buffer,'\n',offset,end-offset);
                if(sep>=0){ line.Append(buffer,offset,sep-offset);offset=sep+1;return line.ToString(); }
                line.Append(buffer,offset,end-offset);offset=end;
            }
            throw new InvalidDataException("Session response too large.");
        }
    }
}

public enum ProcessRole { Cli, CodeHost, SandboxService, Desktop, Unclassified, AppServer, AcpAdapter, ExecServer }
public sealed record CodexProcess(int Id,ProcessRole Role,DateTimeOffset? Started,string? Image)
{
    public string Elapsed => Started is {} at ? (DateTimeOffset.UtcNow-at).ToString(@"d\.hh\:mm\:ss") : "Unknown";
    public string Display => $"{CodexProcesses.Label(Role)}    PID {Id}    Started {Started?.ToLocalTime():g}    Elapsed {Elapsed}";
}
public static class CodexProcesses
{
    public static ProcessRole Classify(string name,string? image) => name.ToLowerInvariant() switch
    {
        "codex-code-mode-host"=>ProcessRole.CodeHost,
        "codex-windows-sandbox-service"=>ProcessRole.SandboxService,
        "codex-acp"=>ProcessRole.AcpAdapter,
        "codex-exec-server"=>ProcessRole.ExecServer,
        "codex" when image==null=>ProcessRole.Unclassified,
        "codex" when image!.Contains(@"\WindowsApps\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)
            && !image.Contains(@"\resources\",StringComparison.OrdinalIgnoreCase)=>ProcessRole.Desktop,
        "codex"=>ProcessRole.Cli,
        _=>ProcessRole.Unclassified
    };
    public static CodexProcess[] Snapshot()
    {
        var list=new List<CodexProcess>();
        foreach(var name in new[]{"codex","codex-code-mode-host","codex-windows-sandbox-service","codex-acp","codex-exec-server"})
            foreach(var proc in Process.GetProcessesByName(name))
                using(proc)
                {
                    DateTimeOffset? start=null; string? path=null;
                    try{start=proc.StartTime;}catch{}
                    try{path=proc.MainModule?.FileName;}catch{}
                    list.Add(new(proc.Id,Classify(name,path),start,path));
                }
        return list.OrderBy(p=>p.Started).ToArray();
    }
    // The process view and shared runtime updates request role hints. Filter locally to
    // two documented entry points, never returning command lines or prompts.
    // A prompt containing the words "app-server" does not make an agent a server.
    const string RoleCheck="""
        $ErrorActionPreference='Stop'
        $filter="(Name='codex.exe' AND CommandLine LIKE '%app-server%') OR (Name='node.exe' AND CommandLine LIKE '%codex-acp%')"
        foreach($p in Get-CimInstance -ClassName Win32_Process -Filter $filter -Property ProcessId,Name,CommandLine){
            $s=$p.CommandLine -replace '\\','/'
            if($p.Name -eq 'codex.exe' -and $s -match '^\s*(?:"(?:[^"]*/)?codex(?:\.exe)?"|(?:[^\s"]*/)?codex(?:\.exe)?)\s+(?:"app-server"|app-server)(?:$|\s)'){
                'S'+$p.ProcessId
            }elseif($p.Name -eq 'node.exe' -and $s -match '^\s*(?:"(?:[^"]*/)?node(?:\.exe)?"|(?:[^\s"]*/)?node(?:\.exe)?)\s+(?:"[^"]*/@agentclientprotocol/codex-acp/[^"]+\.[cm]?js"|[^\s"]*/@agentclientprotocol/codex-acp/[^\s"]+\.[cm]?js)(?:$|\s)'){
                'A'+$p.ProcessId
            }
        }
        """;
    public static async Task<CodexProcess[]> DetailedSnapshot(CancellationToken token)
    {
        var fallback=Snapshot();
        if(!File.Exists(Processes.WindowsPowerShell))return fallback;
        var query=Processes.StartInfo(Processes.WindowsPowerShell,"-NoLogo","-NoProfile","-NonInteractive","-Command",RoleCheck);
        ToolActivation.Minimal(query);
        query.WorkingDirectory=Environment.SystemDirectory;
        long start=DateTime.UtcNow.Ticks;
        var result=await Processes.Run(query,6,token,4096,false);
        token.ThrowIfCancellationRequested();
        if(result.ExitCode!=0)return fallback;
        var items=Snapshot().ToList();
        foreach(var row in result.StandardOutput.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            if(row.Length<2 || !int.TryParse(row[1..],out int id) || id<=0)continue;
            int index=items.FindIndex(item=>item.Id==id);
            if(row[0]=='S' && index>=0 && items[index] is {Role:ProcessRole.Cli,Started:{} since} && since.UtcTicks<=start)
                items[index]=items[index] with {Role=ProcessRole.AppServer};
            if(row[0]=='A' && index<0)
            {
                try
                {
                    using var proc=Process.GetProcessById(id);
                    DateTimeOffset born=proc.StartTime;
                    if(born.UtcTicks<=start && proc.ProcessName.Equals("node",StringComparison.OrdinalIgnoreCase))
                        items.Add(new(id,ProcessRole.AcpAdapter,born,proc.MainModule?.FileName));
                }
                catch(Exception e) when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}
            }
        }
        return items.OrderBy(p=>p.Started).ToArray();
    }
    public static string Label(ProcessRole role)=>role switch
    {
        ProcessRole.Cli=>"CLI process",ProcessRole.CodeHost=>"code host",ProcessRole.SandboxService=>"sandbox service",
        ProcessRole.AppServer=>"Codex App Server",ProcessRole.AcpAdapter=>"ACP adapter",ProcessRole.ExecServer=>"execution server",
        ProcessRole.Desktop=>"desktop process",_=>"unclassified process"
    };
    public static string Summary(IEnumerable<CodexProcess> processes) =>
        string.Join("    •    ",processes.GroupBy(p=>p.Role).Select(g=>
        {
            string role=Label(g.Key);
            return g.Count()+" "+role+(g.Count()==1?"":role.EndsWith("process")?"es":"s");
        }));
}
