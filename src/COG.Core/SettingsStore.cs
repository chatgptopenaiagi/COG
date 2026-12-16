using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cog;

public sealed record SettingChange(string Name, string Before, string After)
{
    public override string ToString() => $"{Name}    {Before}  →  {After}";
}
public sealed record RestorePreview(string Source, string Sha256, string ExpectedFingerprint,
    SettingChange[] Changes, bool Legacy);

public sealed class SettingsStore(string root)
{
    static readonly JsonSerializerOptions Formatting = new() { WriteIndented = true };
    public string FilePath => Path.Combine(root,"settings.json");
    public string BackupDirectory => Path.Combine(root,"settings-backups");
    public string Fingerprint => File.Exists(FilePath) ? Digest(FilePath) : "missing";
    static string Digest(string file)
    {
        using var stream=File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    static Settings Decode(byte[] bytes)
    {
        if (bytes.Length>64_000) throw new InvalidDataException("Settings are too large.");
        var node=JsonNode.Parse(bytes)?.AsObject() ?? throw new InvalidDataException("Settings are empty.");
        int version=node["SchemaVersion"]?.GetValue<int>() ?? 2;
        if(version is <1 or >3) throw new NotSupportedException("Unsupported COG settings version.");
        var s=node.Deserialize<Settings>() ?? throw new InvalidDataException();
        if(version<3)
        {
            s.SchemaVersion=3;
            s.FollowHome=string.IsNullOrWhiteSpace(s.CodexHome) || Discovery.Paths.Equals(s.CodexHome,CodexDirectory.Default);
            // Do not migrate a false Chrome classification.
            if(s.UngoogledConfirmed && !Browser.IsChromium(s.BrowserPath)) s.UngoogledConfirmed=false;
        }
        if(s.FollowHome || string.IsNullOrWhiteSpace(s.CodexHome)) s.CodexHome=CodexDirectory.Effective;
        return s;
    }
    public Settings Load()
    {
        if(!File.Exists(FilePath)) return new() {FollowHome=true};
        if(new FileInfo(FilePath).Length>64_000) throw new InvalidDataException("Settings are too large.");
        var settings=Decode(File.ReadAllBytes(FilePath));
        // A disconnected network drive or moved recent project must not hide valid
        // settings or stall startup. Launch and save still require a real folder.
        settings.Validate(requireProject:false);
        return settings;
    }
    public string? Backup()
    {
        if (!File.Exists(FilePath)) return null;
        if (new FileInfo(FilePath).Length>2_000_000) throw new InvalidDataException("Refusing to overwrite oversized settings.");
        LocalData.SecureDirectory(BackupDirectory);
        string name=Path.Combine(BackupDirectory,"v3-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff")+"-"+Guid.NewGuid().ToString("N")+".dpapi");
        byte[] plain=File.ReadAllBytes(FilePath);
        try
        {
            byte[] encrypted=Dpapi.Protect(plain);
            string hash=Convert.ToHexString(SHA256.HashData(encrypted));
            LocalData.AtomicWrite(name,encrypted);
            LocalData.AtomicWrite(name+".sha256",Encoding.ASCII.GetBytes(hash));
            if(!Verify(name)) throw new InvalidDataException("Backup checksum mismatch.");
        }
        finally {CryptographicOperations.ZeroMemory(plain);}
        // Retire only backups owned by this format. Preserve legacy rollback points.
        foreach (var old in Backups().Where(p=>Path.GetFileName(p).StartsWith("v3-",StringComparison.Ordinal)).Skip(10))
        {
            File.Delete(old); File.Delete(old+".sha256");
        }
        return name;
    }
    public IReadOnlyList<string> Backups()=>Directory.Exists(BackupDirectory)
        ? Directory.GetFiles(BackupDirectory,"*.dpapi").OrderByDescending(File.GetLastWriteTimeUtc).ThenByDescending(p=>p).ToArray() : [];
    public bool Verify(string backup)
    {
        if (!Backups().Contains(backup,Discovery.Paths) || new FileInfo(backup).Length>2_100_000) return false;
        string sidecar=backup+".sha256";
        if (!File.Exists(sidecar)) return !Path.GetFileName(backup).StartsWith("v3-",StringComparison.Ordinal);
        return new FileInfo(sidecar).Length==64 && File.ReadAllText(sidecar)==Digest(backup);
    }
    private byte[] ReadBackup(string path)
    {
        if (!Verify(path)) throw new InvalidDataException("Unrecognized backup or checksum mismatch.");
        return Dpapi.Unprotect(File.ReadAllBytes(path));
    }
    public string? Save(Settings settings,string? expected=null)
    {
        settings.Validate();
        LocalData.SecureDirectory(root);
        var original=Fingerprint;
        if (expected!=null && original!=expected) throw new InvalidOperationException("COG settings changed. Refresh the preview.");
        JsonObject? old=null;
        if (File.Exists(FilePath) && new FileInfo(FilePath).Length<=64_000)
        {
            try { old=JsonNode.Parse(File.ReadAllBytes(FilePath)) as JsonObject; }
            catch (JsonException) { }
            if (old?["SchemaVersion"]?.GetValue<int>()>3) throw new NotSupportedException("Preserving newer COG settings.");
        }
        var changes=JsonSerializer.SerializeToNode(settings)!.AsObject();
        old ??= [];
        foreach(var item in changes) old[item.Key]=item.Value?.DeepClone();
        var bytes=JsonSerializer.SerializeToUtf8Bytes(old,Formatting);
        if(bytes.Length>64_000) throw new InvalidDataException("Settings are too large.");
        var backup=Backup();
        if(original!=Fingerprint) throw new InvalidOperationException("COG settings changed before save.");
        LocalData.AtomicWrite(FilePath,bytes);
        return backup;
    }
    public static SettingChange[] Diff(Settings current, Settings proposed)
    {
        var before=JsonSerializer.SerializeToNode(current)!.AsObject();
        var after=JsonSerializer.SerializeToNode(proposed)!.AsObject();
        return before.Where(item=>item.Key!=nameof(Settings.SchemaVersion) && !JsonNode.DeepEquals(item.Value,after[item.Key]))
            .Select(item=>new SettingChange(item.Key,item.Value?.ToString()??"",after[item.Key]?.ToString()??"")).ToArray();
    }
    public RestorePreview Preview(string source)
    {
        string fingerprint=Fingerprint;
        byte[] bytes=ReadBackup(source);
        try
        {
            var backup=Decode(bytes);
            var current=File.Exists(FilePath) ? Decode(File.ReadAllBytes(FilePath)) : new Settings{FollowHome=true};
            return new(source,Digest(source),fingerprint,Diff(current,backup),!File.Exists(source+".sha256"));
        }
        finally {CryptographicOperations.ZeroMemory(bytes);}
    }
    public void RestoreSelected(RestorePreview preview,IEnumerable<string> names,bool authorized)
    {
        if(!authorized || Fingerprint!=preview.ExpectedFingerprint || Digest(preview.Source)!=preview.Sha256)
            throw new InvalidOperationException("Restore needs a fresh review and authorization.");
        var selection=names.ToHashSet(StringComparer.Ordinal);
        var fresh=Preview(preview.Source);
        if(selection.Count==0 || !fresh.Changes.SequenceEqual(preview.Changes) ||
           !selection.IsSubsetOf(fresh.Changes.Select(c=>c.Name))) throw new InvalidOperationException("Select reviewed settings only.");
        byte[] bytes=ReadBackup(preview.Source);
        try
        {
            var current=File.Exists(FilePath)?Decode(File.ReadAllBytes(FilePath)):new Settings{FollowHome=true};
            var backup=Decode(bytes);
            foreach(var field in typeof(Settings).GetProperties().Where(p=>selection.Contains(p.Name)))
                field.SetValue(current,field.GetValue(backup));
            if(current.FollowHome) current.CodexHome=CodexDirectory.Effective;
            if(!Browser.IsChromium(current.BrowserPath)) current.UngoogledConfirmed=false;
            Save(current,preview.ExpectedFingerprint);
        }
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    // Exact rollback for an authorized failed transaction, including malformed prior bytes.
    public void Restore(string backup,bool authorized,string expectedFingerprint,bool validate=true)
    {
        if(!authorized || expectedFingerprint!=Fingerprint) throw new InvalidOperationException("Stale settings or missing authorization.");
        byte[] bytes=ReadBackup(backup);
        try
        {
            if(validate) Decode(bytes).Validate();
            Backup();
            if(expectedFingerprint!=Fingerprint) throw new InvalidOperationException("Settings changed.");
            LocalData.AtomicWrite(FilePath,bytes);
        }
        finally {CryptographicOperations.ZeroMemory(bytes);}
    }
    public static string Export(Settings s) => JsonSerializer.Serialize(new
    {
        s.SchemaVersion,s.PollSeconds,s.MonitorEnabled,s.ExpertMode,s.DarkTheme,s.NoAlternateScreen,
        s.UseMxcSandbox,s.FollowHome,TerminalHost=Enum.TryParse<HostMode>(s.TerminalHost,out var host)&&Enum.IsDefined(host)?host.ToString():"Automatic"
    },Formatting);
}

public sealed class ProjectHistory(string root)
{
    public sealed record Project(string Directory,bool Favorite,DateTimeOffset? Opened)
    {
        public override string ToString() => Directory;
    }
    string FilePath=>Path.Combine(root,"projects.dpapi");
    public Project[] Read()
    {
        if(!File.Exists(FilePath)) return [];
        if(new FileInfo(FilePath).Length>1_000_000) throw new InvalidDataException();
        var data=Dpapi.Unprotect(File.ReadAllBytes(FilePath));
        try{return JsonSerializer.Deserialize<Project[]>(data)??[];}
        finally {CryptographicOperations.ZeroMemory(data);}
    }
    public void Update(string path,bool? favorite=null,bool remove=false)
    {
        if(!Path.IsPathFullyQualified(path)) throw new ArgumentException();
        path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var entries=Read().ToList();
        var previous=entries.FirstOrDefault(e=>Discovery.Paths.Equals(e.Directory,path));
        if(previous!=null) entries.Remove(previous);
        if(!remove) entries.Insert(0,new(path,favorite??previous?.Favorite??false,favorite==null?DateTimeOffset.UtcNow:previous?.Opened));
        LocalData.SecureDirectory(root);
        LocalData.AtomicWrite(FilePath,Dpapi.Protect(JsonSerializer.SerializeToUtf8Bytes(
            entries.Where(e=>e.Favorite).Concat(entries.Where(e=>!e.Favorite && e.Opened!=null).OrderByDescending(e=>e.Opened).Take(20)))));
    }
}
