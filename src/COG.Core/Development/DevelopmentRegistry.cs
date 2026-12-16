using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Cog;

public sealed class DevelopmentState
{
    [JsonPropertyName("schema_version")]public int Schema {get;init;}=2;
    public long Revision {get;set;}
    [JsonIgnore] internal string Stamp {get;set;}="";
    public DateTimeOffset Saved {get;set;}
    public List<DevelopmentTool> Instruments {get;set;}=[];
    public List<TestEvidence> Evidence {get;set;}=[];
    public List<string> History {get;init;}=[];
    public List<EnvironmentRecipe> Profiles {get;init;}=[];
    public Dictionary<string,ActivationChoice> Projects {get;init;}=new(StringComparer.OrdinalIgnoreCase);
    public ActivationChoice? Default {get;set;}
    public DevelopmentTool? Find(string key)=>Instruments.FirstOrDefault(r=>r.Key==key);
    public DevelopmentTool? Select(string id,string? version=null)
    {
        return Instruments.Where(i=>i.Id==id && i.Available && i.Variant!="ACP dependency" && DevelopmentRegistry.VersionMatches(i.Version,version))
            .OrderByDescending(i=>i.Preferred).ThenByDescending(i=>i.ActiveAllowed).ThenByDescending(i=>i.OnPath&&!i.Shadowed)
            .ThenByDescending(i=>i.Evidence is EvidenceKind.RegisteredDigest or EvidenceKind.ManagedDigest)
            .ThenByDescending(i=>i.Architecture==Tools.Platform)
            .ThenByDescending(i=>i.Level).ThenByDescending(i=>Discovery.ParseVersion(i.Version)).FirstOrDefault();
    }
}

public sealed class DevelopmentRegistry(string root)
{
    internal static readonly JsonSerializerOptions Options=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower,Converters={new JsonStringEnumConverter()},MaxDepth=48,WriteIndented=true
    };
    public string Folder=>Path.Combine(root,"development");
    public string Inventory=>Path.Combine(Folder,"instruments.json");
    string Private=>Path.Combine(Folder,"state.dpapi");
    string Backups=>Path.Combine(Folder,"recovery");
    public static bool VersionMatches(string value,string? requirement)
    {
        if(string.IsNullOrWhiteSpace(requirement) || requirement=="*")return true;
        if(value=="")return false;
        if(value==requirement || value.StartsWith(requirement+".",StringComparison.Ordinal) ||
            value.StartsWith(requirement+"+",StringComparison.Ordinal) || value.StartsWith(requirement+"-",StringComparison.Ordinal))return true;
        return Tools.Satisfies(value.Split('+')[0],requirement);
    }
    static void Check(DevelopmentState state)
    {
        if(state.Schema!=2 || state.Instruments==null || state.Revision<0 || state.Evidence==null || state.Projects==null ||
           state.History==null || state.Profiles==null || state.Instruments.Any(i=>i==null || i.Id==null ||
               i.Path==null || i.Fingerprint==null || i.VerifiedInputs==null || i.Capabilities==null) ||
           state.Instruments.Select(i=>i.Key).Distinct().Count()!=state.Instruments.Count)
            throw new InvalidDataException("Unknown registry schema or duplicate records.");
        foreach(var item in state.Instruments)
        {
            if(!DevelopmentCatalog.Items.ContainsKey(item.Id) || !Path.IsPathFullyQualified(item.Path) ||
                item.Key!=DevelopmentTool.Identity(item.Id,item.Path) || !Enum.IsDefined(item.Condition) ||
                !Enum.IsDefined(item.Evidence) || !Enum.IsDefined(item.Level) ||
                item.Fingerprint!="" && !Regex.IsMatch(item.Fingerprint,@"^[a-f0-9]{64}$",RegexOptions.IgnoreCase))
                throw new InvalidDataException("An instrument has invalid identity or metadata.");
        }
        foreach(var profile in state.Profiles)profile.Validate();
        if(state.Profiles.DistinctBy(p=>p.Id).Count()!=state.Profiles.Count)throw new InvalidDataException("Duplicate development profiles.");
    }
    static byte[] Bounded(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        if(stream.Length>64L*1024*1024)throw new InvalidDataException("Registry exceeds the local import size limit.");
        var copy=new byte[stream.Length];stream.ReadExactly(copy);return copy;
    }
    static DevelopmentState Decode(string path)
    {
        byte[] cipher=Bounded(path);
        string stamp=Convert.ToHexStringLower(SHA256.HashData(cipher));
        var data=Dpapi.Unprotect(cipher);
        try
        {
            using var doc=JsonDocument.Parse(data);
            if(doc.RootElement.GetProperty("schema_version").GetInt32()==1)
                return new(){Instruments=Migrate(doc.RootElement),Stamp=stamp};
            var state=JsonSerializer.Deserialize<DevelopmentState>(data,Options)??throw new InvalidDataException();
            Check(state);state.Stamp=stamp;return state;
        }
        finally{CryptographicOperations.ZeroMemory(data);}
    }
    public DevelopmentState Load()=>File.Exists(Private)?Decode(Private):new();
    public void Save(DevelopmentState data,string reason)
    {
        Check(data);
        using var guard=new InstallStore(root).Acquire();
        InstallFiles.DirectorySafe(Folder);
        InstallFiles.DirectorySafe(Backups);
        var current=Load();
        if(current.Revision!=data.Revision || current.Stamp!=data.Stamp)
            throw new InvalidOperationException("The registry changed during this operation. Refresh and retry.");
        Write(data,reason,true);
    }
    void Write(DevelopmentState data,string reason,bool backupExisting)
    {
        if(backupExisting && File.Exists(Private))
        {
            var bytes=Bounded(Private);
            string key=DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff")+"-"+Guid.NewGuid().ToString("N")[..8];
            string backup=Path.Combine(Backups,key+".dpapi");
            LocalData.AtomicWrite(backup,bytes);
            LocalData.AtomicWrite(backup+".sha256",System.Text.Encoding.ASCII.GetBytes(Convert.ToHexStringLower(SHA256.HashData(bytes))));
        }
        data.Revision++;data.Saved=DateTimeOffset.UtcNow;
        data.History.Add(data.Saved.ToString("O")+"  "+EngineeringTable.Safe(reason));
        if(data.History.Count>400)data.History.RemoveRange(0,data.History.Count-400);
        if(data.Evidence.Count>500)data.Evidence.RemoveRange(0,data.Evidence.Count-500);
        var payload=JsonSerializer.SerializeToUtf8Bytes(data,Options);
        try
        {
            byte[] cipher=Dpapi.Protect(payload);
            if(cipher.Length>64L*1024*1024)throw new InvalidDataException("This inventory exceeds the local storage limit. Narrow the scan.");
            LocalData.AtomicWrite(Private,cipher);
            data.Stamp=Convert.ToHexStringLower(SHA256.HashData(cipher));
        }
        finally{CryptographicOperations.ZeroMemory(payload);}
        // Local read projection contains no test output, profile choices, credentials or command lines.
        // Changes to the projection cannot authorize execution.
        LocalData.AtomicWrite(Inventory,Export(data.Instruments));
        foreach(string last in Copies().Skip(15)){File.Delete(last);File.Delete(last+".sha256");}
    }
    public string[] Copies()=>Directory.Exists(Backups)?Directory.EnumerateFiles(Backups,"*.dpapi").OrderDescending().ToArray():[];
    public byte[] Export(IEnumerable<DevelopmentTool> selection)=>
        JsonSerializer.SerializeToUtf8Bytes(new{schema_version=2,instruments=selection.ToArray()},Options);
    public static List<DevelopmentTool> Migrate(JsonElement root)
    {
        if(root.GetProperty("schema_version").ToString()!="1")throw new InvalidDataException("Unknown legacy instrument format.");
        var result=new List<DevelopmentTool>();
        foreach(var row in root.GetProperty("instruments").EnumerateArray())
        {
            if(row.ValueKind!=JsonValueKind.Object || !row.TryGetProperty("executable_path",out var file) ||
                !row.TryGetProperty("id",out var identifier) || file.ValueKind!=JsonValueKind.String || identifier.ValueKind!=JsonValueKind.String)continue;
            string path=file.GetString()??"";
            if(!DevelopmentSources.LocalPath(path))continue;
            string id=DevelopmentSources.IdFor(identifier.GetString()??"",path);
            if(!DevelopmentCatalog.Items.ContainsKey(id) || !DevelopmentSources.ValidMapping(id,path))continue;
            result.Add(LocationOnly(id,path));
        }
        return result.DistinctBy(r=>r.Key).ToList();
    }
    static DevelopmentTool LocationOnly(string id,string path)=>new()
    {
        Id=id,Key=DevelopmentTool.Identity(id,path),Path=Path.GetFullPath(path),
        Source="Imported location",Condition=ToolCondition.Untested,Level=VerificationLevel.Untested,
        Limitation="Location only. Rescan before activation."
    };
    public static DevelopmentTool[] ReadExchange(string file)
    {
        var bytes=Bounded(file);
        using var json=JsonDocument.Parse(bytes.AsMemory(bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble)?3:0));
        var root=json.RootElement;
        string schema=root.GetProperty("schema_version").ToString();
        if(schema=="1")return [..Migrate(root)];
        if(schema!="2")throw new InvalidDataException("Unsupported inventory version.");
        var entries=root.GetProperty("instruments").Deserialize<List<DevelopmentTool>>(Options)??throw new InvalidDataException();
        Check(new(){Instruments=entries});
        return entries.Where(e=>DevelopmentSources.LocalPath(e.Path) && (DevelopmentSources.ValidMapping(e.Id,e.Path) ||
            e.Definition.Activation==ActivationKind.Metadata)).Select(e=>LocationOnly(e.Id,e.Path)).ToArray();
    }
    public DevelopmentState Preview(string backup)
    {
        if(!Copies().Contains(backup,Discovery.Paths) || !File.Exists(backup+".sha256") ||
           Convert.ToHexStringLower(SHA256.HashData(Bounded(backup)))!=File.ReadAllText(backup+".sha256"))
            throw new InvalidDataException("The registry backup did not pass its SHA-256 check.");
        return Decode(backup);
    }
    public string? DamagedFingerprint()
    {
        if(!File.Exists(Private))return null;
        try{_ = Decode(Private);return null;}
        catch(Exception ex) when(ex is not (IOException or UnauthorizedAccessException))
        {
            return Convert.ToHexStringLower(SHA256.HashData(Bounded(Private)));
        }
    }
    public void RecoverDamaged(string backup,string damaged,string expectedBackup)
    {
        using var guard=new InstallStore(root).Acquire();
        if(damaged.Length!=64 || damaged!=DamagedFingerprint())
            throw new InvalidOperationException("The damaged inventory changed after preview. Check it again.");
        var saved=Preview(backup);
        if(saved.Stamp!=expectedBackup)throw new InvalidOperationException("The backup changed after preview.");
        var cipher=Bounded(Private);
        if(Convert.ToHexStringLower(SHA256.HashData(cipher))!=damaged)
            throw new InvalidOperationException("Another process changed this inventory.");
        LocalData.AtomicWrite(Path.Combine(Backups,"unreadable-"+Guid.NewGuid().ToString("N")+".bin"),cipher);
        saved.Instruments=saved.Instruments.Select(record=>LocationOnly(record.Id,record.Path)).ToList();
        Write(saved,"Recovered a damaged inventory. Recheck restored locations before use.",false);
    }
    public static string Fingerprint(DevelopmentState state)=>state.Stamp;
    public void Restore(string backup,long revision,string[] keys,bool settingsOnly,string? expectedBackup=null)
    {
        var source=Preview(backup);
        if(expectedBackup!=null && source.Stamp!=expectedBackup)
            throw new InvalidOperationException("The selected backup changed. Review it again.");
        var state=Load();
        if(state.Revision!=revision)throw new InvalidOperationException("The registry changed after preview.");
        if(settingsOnly)
        {
            state.Default=source.Default;
            state.Projects.Clear();foreach(var pair in source.Projects)state.Projects[pair.Key]=pair.Value;
            state.Profiles.Clear();state.Profiles.AddRange(source.Profiles);
        }
        else
        {
            foreach(var item in source.Instruments.Where(t=>keys.Contains(t.Key)))
            {
                state.Instruments.RemoveAll(r=>r.Key==item.Key);
                state.Instruments.Add(LocationOnly(item.Id,item.Path));
            }
        }
        Save(state,settingsOnly?"Restored activation and profile choices":"Restored selected instrument records");
    }
    public void ApplyEvidence(DevelopmentState state,TestEvidence evidence)
    {
        var record=state.Find(evidence.ToolKey)??throw new InvalidOperationException("Rescan this tool before saving evidence.");
        if(record.Fingerprint!=evidence.Fingerprint)throw new InvalidOperationException("The selected program changed during verification.");
        bool retain=evidence.Condition==ToolCondition.Verified && evidence.Level<record.Level && record.Condition==ToolCondition.Verified;
        var item=record with
        {
            Version=evidence.Version==""?record.Version:evidence.Version,
            Condition=evidence.Condition,Level=retain?record.Level:evidence.Level,LastTest=retain?record.LastTest:evidence.Activity,LastExitCode=evidence.Commands.LastOrDefault()?.ExitCode,
            LastSuccess=evidence.Condition==ToolCondition.Verified?evidence.Started:record.LastSuccess,
            Limitation=evidence.Condition==ToolCondition.Verified?"":evidence.Outcome,
            Capabilities=evidence.Condition==ToolCondition.Verified?record.Capabilities.Append(evidence.Activity).Distinct().ToArray():[],
            VerifiedInputs=retain?record.VerifiedInputs:evidence.Condition==ToolCondition.Verified?evidence.Inputs??[]:[],
            Architectures=evidence.Targets.Length>0?evidence.Targets:record.Architectures
        };
        state.Instruments[state.Instruments.IndexOf(record)]=item;
        state.Evidence.Add(evidence);
    }
}
