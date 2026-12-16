using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cog;

public enum ClientKind { JetBrains, Zed, AndroidStudio }
public sealed record ClientInstallation(ClientKind Kind,string Name,string File,string Version,string Config,string Support,string State)
{
    public override string ToString()=>$"{Name}   {Version}   •   {State}";
}
public sealed record ClientEdit(ClientInstallation Client,string BeforeHash,string Property,string Inserted,bool Created,
    string Description);

public static class AcpClients
{
    const string Key="Codex via COG";
    static readonly JsonDocumentOptions Options=new(){AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip,MaxDepth=40};
    static string Backup(ClientKind kind)=>Path.Combine(LocalData.Root,"state","ide-"+kind+".dpapi");
    static readonly string[] JetBrainsNames=["idea64","pycharm64","clion64","webstorm64","rider64","goland64","phpstorm64","rustrover64","datagrip64","rubymine64"];
    public static bool Running(ClientKind kind)
    {
        foreach(string name in kind switch {ClientKind.JetBrains=>JetBrainsNames,ClientKind.Zed=>["zed","zed-editor"],_=>["studio64"]})
            foreach(var process in Process.GetProcessesByName(name))using(process)return true;
        return false;
    }
    static string Status(string config)
    {
        if(config=="")return "Check integration in the IDE";
        if(!File.Exists(config))return "No user configuration";
        try
        {
            using var json=JsonDocument.Parse(GuardedText.Read(config).Text,Options);
            if(!json.RootElement.TryGetProperty("agent_servers",out var servers))return "No custom agents";
            if(servers.TryGetProperty(Key,out _))return "COG entry present • IDE untested";
            return servers.EnumerateObject().Any(e=>e.Name.Contains("codex",StringComparison.OrdinalIgnoreCase) ||
                e.Value.ValueKind==JsonValueKind.Object && e.Value.TryGetProperty("command",out var c) && c.ValueKind==JsonValueKind.String &&
                (c.GetString()??"").Contains("codex",StringComparison.OrdinalIgnoreCase))?"Existing Codex entry • untouched":"No Codex entry detected";
        }
        catch{return "Check IDE settings • format not recognized";}
    }
    public static ClientInstallation[] Discover()
    {
        string programs=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string user=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var results=new List<ClientInstallation>();
        void Add(ClientKind kind,string name,string path)
        {
            if(!File.Exists(path) || results.Any(r=>Discovery.Paths.Equals(r.File,path)))return;
            string config=kind switch
            {
                ClientKind.Zed=>Path.Combine(roaming,"Zed","settings.json"),
                ClientKind.JetBrains=>Path.Combine(user,".jetbrains","acp.json"),_=>""
            };
            var support=kind switch
            {
                ClientKind.Zed=>"Custom ACP server. Requires a Zed build with external agents.",
                ClientKind.JetBrains=>"Requires AI Assistant with custom agents enabled. Shared JetBrains configuration.",
                _=>"Check agent support in this Android Studio build. IDE-managed setup only."
            };
            string version="Version unknown";
            try{version=FileVersionInfo.GetVersionInfo(path).ProductVersion??version;}catch{}
            results.Add(new(kind,name,path,version,config,support,Status(config)));
        }
        foreach(string root in new[]{programs,Path.Combine(local,"Programs"),Path.Combine(programs,"JetBrains"),
            Path.Combine(local,"JetBrains","Toolbox","apps")})
        {
            Add(ClientKind.AndroidStudio,"Android Studio",Path.Combine(root,"Android","Android Studio","bin","studio64.exe"));
            Add(ClientKind.Zed,"Zed",Path.Combine(root,"Zed","Zed.exe"));
            if(!Directory.Exists(root) || root==programs)continue;
            try
            {
                foreach(string folder in Directory.EnumerateDirectories(root).Take(120))
                    foreach(string name in JetBrainsNames)
                        Add(ClientKind.JetBrains,Path.GetFileName(folder),Path.Combine(folder,"bin",name+".exe"));
            }
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        foreach(var file in Discovery.OnPath("zed.exe"))Add(ClientKind.Zed,"Zed",file);
        return [..results];
    }
    static (int Start,bool Empty,bool Parent,JsonElement? Entry) Inspect(string source)
    {
        using var doc=JsonDocument.Parse(source,Options);
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("A JSON settings object is required.");
        var targets=root.EnumerateObject().Where(e=>e.Name=="agent_servers").ToArray();
        if(targets.Length>1)throw new InvalidDataException("Duplicate agent lists. Review the IDE settings.");
        bool parent=targets.Length==0;
        var target=parent?root:targets[0].Value;
        if(target.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Unrecognized agent configuration.");
        var entries=target.EnumerateObject().Where(e=>e.Name==Key).ToArray();
        if(entries.Length>1)throw new InvalidDataException("Ambiguous agent name. No changes were made.");
        // A JSONC file may begin with comments containing a brace. Always
        // insert at the object token, never the first matching character.
        var bytes=Encoding.UTF8.GetBytes(source);
        var reader=new Utf8JsonReader(bytes,new JsonReaderOptions {CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true});
        if(!parent)
            while(reader.Read() && !(reader.CurrentDepth==1 && reader.TokenType==JsonTokenType.PropertyName && reader.ValueTextEquals("agent_servers"))){}
        if(!reader.Read() || reader.TokenType!=JsonTokenType.StartObject)throw new InvalidDataException("Unsupported settings syntax.");
        int pos=Encoding.UTF8.GetCharCount(bytes,0,(int)reader.TokenStartIndex);
        return (pos+1,!target.EnumerateObject().Any(),parent,entries.Length==0?null:entries[0].Value.Clone());
    }
    public static ClientEdit Preview(ClientInstallation client,AcpEndpoint endpoint)
    {
        if(client.Config=="")throw new InvalidOperationException("Use this client's supported custom agent settings.");
        var original=GuardedText.Read(client.Config);
        string source=original.Exists?original.Text:"{}";
        var location=Inspect(source);
        var env=new JsonObject();
        if(!string.IsNullOrEmpty(endpoint.Codex))env["CODEX_PATH"]=endpoint.Codex;
        var entry=new JsonObject {["command"]=endpoint.Command,["args"]=JsonSerializer.SerializeToNode(endpoint.Arguments),["env"]=env};
        if(client.Kind==ClientKind.Zed)entry["type"]="custom";
        if(location.Entry!=null)
        {
            if(JsonNode.DeepEquals(entry,JsonNode.Parse(location.Entry.Value.GetRawText(),documentOptions:Options)))
                return new(client,original.Digest,"","",false,"This adapter is already configured.");
            throw new InvalidOperationException("That agent name is already in use. Restore the earlier COG entry or choose another client.");
        }
        string property=JsonSerializer.Serialize(Key)+": "+entry.ToJsonString();
        string inserted=(location.Parent?"\"agent_servers\": {"+property+"}":property)+(location.Empty?"":",");
        string result=source.Insert(location.Start,inserted);
        if(Inspect(result).Entry is not {} saved || !JsonNode.DeepEquals(entry,JsonNode.Parse(saved.GetRawText(),documentOptions:Options)))
            throw new InvalidDataException("Could not verify the proposed editor entry.");
        return new(client,original.Digest,property,inserted,!original.Exists,
            $"Add {Key} to {client.Name}.\n{client.Config}\n{entry.ToJsonString(new JsonSerializerOptions{WriteIndented=true})}\nOther agents will be preserved.");
    }
    public static void Apply(ClientEdit preview)
    {
        if(preview.Inserted=="")return;
        using var guard=new InstallStore().Acquire();
        if(Running(preview.Client.Kind))throw new InvalidOperationException("Close this IDE before changing its settings.");
        var prior=GuardedText.Read(preview.Client.Config);
        string source=prior.Exists?prior.Text:"{}";
        var position=Inspect(source);
        if(prior.Digest!=preview.BeforeHash || position.Entry!=null)throw new InvalidOperationException("Client settings changed. Preview again.");
        string next=source.Insert(position.Start,preview.Inserted);
        if(Inspect(next).Entry==null)throw new InvalidDataException("Could not verify the new editor entry.");
        // Keep only the generated property. Never back up IDE credentials or other server definitions.
        LocalData.AtomicWrite(Backup(preview.Client.Kind),Dpapi.Protect(JsonSerializer.SerializeToUtf8Bytes(
            preview with {Client=preview.Client with {State="",Support=""},Description=""})));
        prior.Commit(next);
    }
    public static void Restore(ClientInstallation client)
    {
        using var guard=new InstallStore().Acquire();
        if(Running(client.Kind))throw new InvalidOperationException("Close this IDE before restoring its settings.");
        string backup=Backup(client.Kind);
        if(!File.Exists(backup))throw new InvalidOperationException("No COG change is recorded for this client.");
        var saved=JsonSerializer.Deserialize<ClientEdit>(Dpapi.Unprotect(File.ReadAllBytes(backup)))!;
        var doc=GuardedText.Read(client.Config);
        if(saved.Client.Config!=client.Config || Inspect(doc.Text).Entry==null ||
            doc.Text.IndexOf(saved.Property,StringComparison.Ordinal)<0 ||
            doc.Text.IndexOf(saved.Property,StringComparison.Ordinal)!=doc.Text.LastIndexOf(saved.Property,StringComparison.Ordinal))
            throw new InvalidOperationException("The generated entry changed. Existing settings have been preserved.");
        string next;
        if(doc.Text.Contains(saved.Inserted,StringComparison.Ordinal))
            next=doc.Text.Replace(saved.Inserted,"",StringComparison.Ordinal);
        else next=doc.Text.Replace(saved.Property+",","",StringComparison.Ordinal);
        if(next==doc.Text || Inspect(next).Entry!=null)throw new InvalidOperationException("Client settings changed. No safe automatic restoration is available.");
        doc.Commit(saved.Created && next=="{}"?null:next);
        File.Delete(backup);
    }
}

// Use optimistic concurrency and retain the original UTF-8 BOM. Do not copy entire
// config files into diagnostics or backups when an owned section is enough.
public sealed record GuardedText(string FileName,string Text,bool Exists,bool Bom,string Digest)
{
    static readonly UTF8Encoding Utf8=new(false,true);
    public static GuardedText Read(string path)
    {
        if(!Path.IsPathFullyQualified(path))throw new InvalidOperationException("An absolute settings path is required.");
        for(var dir=new FileInfo(path).Directory;dir!=null;dir=dir.Parent)InstallFiles.NoLink(dir.FullName);
        InstallFiles.NoLink(path);
        if(!File.Exists(path))return new(path,"",false,false,"absent");
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if(file.Length>4_194_304)throw new InvalidDataException("This configuration is too large to edit safely.");
        var bytes=new byte[file.Length];file.ReadExactly(bytes);
        bool bom=bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        return new(path,Utf8.GetString(bytes,bom?3:0,bytes.Length-(bom?3:0)),true,bom,Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
    public void Commit(string? text)
    {
        var dir=Path.GetDirectoryName(FileName)!;
        if(Read(FileName).Digest!=Digest)throw new InvalidOperationException("The file changed during preview. No changes were applied.");
        if(!Directory.Exists(dir))Directory.CreateDirectory(dir);
        InstallFiles.NoLink(dir);
        if(Read(FileName).Digest!=Digest)throw new InvalidOperationException("The file changed during preview. No changes were applied.");
        if(text==null){if(Exists)File.Delete(FileName);return;}
        if(Exists && text==Text)return;
        byte[] content=Bom?[..Encoding.UTF8.Preamble,..Utf8.GetBytes(text)]:Utf8.GetBytes(text);
        if(Exists)
        {
            string staging=Path.Combine(dir,".cog-"+Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                using(var output=new FileStream(staging,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {output.Write(content);output.Flush(true);}
                if(Read(FileName).Digest!=Digest)throw new InvalidOperationException("The file changed. Review the new preview.");
                File.Replace(staging,FileName,null);
            }
            finally{if(File.Exists(staging))File.Delete(staging);}
        }
        else {using var file=new FileStream(FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None);file.Write(content);}
    }
}
