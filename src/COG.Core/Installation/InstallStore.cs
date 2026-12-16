using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Cog;

public sealed record InstallReceipt(Guid Key,ToolId Id,string Version,string Directory,string Entry,string Publisher,
    string Package,string Evidence,string Fingerprint,string TreeHash,DateTimeOffset VerifiedAt,
    string Architecture,ToolId[] Dependencies,string[] Capabilities,string? ExternalCodex=null,string? BundledCodex=null)
{
    public string FullName => InstallFiles.Child(Directory,Entry);
    public Dictionary<string,string> Companions {get;init;}=[];
    public string[] NodeRanges {get;init;}=[];
    public string? CodexRange {get;init;}
    // Installation dependencies such as npm are not necessarily needed to run a package.
    [System.Text.Json.Serialization.JsonIgnore]
    public ToolId? Runtime=>Id switch
    {
        ToolId.Acp or ToolId.Npm=>ToolId.Node,
        ToolId.Codex when Package==ReleaseCatalog.Cli=>ToolId.Node,
        ToolId.Gradle or ToolId.Kotlin=>ToolId.Java,
        ToolId.Flutter=>ToolId.Git,_=>null
    };
    public bool Accepts(string version)=>Runtime switch
    {
        ToolId.Node=>NodeRanges.All(r=>Tools.Satisfies(version,r)),
        ToolId.Java when Id==ToolId.Gradle=>InstallPlanner.JavaSupported(Version,version),
        _=>true
    };
    public override string ToString()=>$"{Id.Label()} {Version}  ·  {VerifiedAt.ToLocalTime():g}";
}
public sealed class InstallIndex
{
    public int Schema {get;init;}=1;
    public long Revision {get;set;}
    public string Location {get;set;}="";
    public bool NotifyUpdates {get;set;}
    public List<InstallReceipt> Versions {get;init;}=[];
    public Dictionary<ToolId,Guid> Active {get;init;}=[];
    public Dictionary<ToolId,string> External {get;init;}=[];
    public Dictionary<string,string> Reviewed {get;init;}=[];
    public Dictionary<ToolId,string> Pins {get;init;}=[];
    public Dictionary<ToolId,string> Ignored {get;init;}=[];
    public Dictionary<ToolId,string> Available {get;init;}=[];
    public Dictionary<ToolId,string> Registered {get;init;}=[];
    public string? AcpCodex {get;set;}
    public InstallReceipt? Selected(ToolId id)=>Active.TryGetValue(id,out var key)?Versions.FirstOrDefault(r=>r.Key==key && r.Id==id):null;
    public IEnumerable<InstallReceipt> Previous(ToolId id)=>Versions.Where(v=>v.Id==id && v.Key!=Active.GetValueOrDefault(id)).Reverse();
    public void Activate(InstallReceipt receipt)
    {
        Versions.RemoveAll(r=>r.Key==receipt.Key);
        Versions.Add(receipt);
        Active[receipt.Id]=receipt.Key;
        External.Remove(receipt.Id);
        Available.Remove(receipt.Id);
    }
    public string? Executable(ToolId id)
    {
        if(External.TryGetValue(id,out var path))return path;
        if(Selected(id) is {} receipt)return receipt.FullName;
        if(id==ToolId.Cargo && Selected(ToolId.Rust) is {} rust)
            return Path.Combine(Path.GetDirectoryName(rust.FullName)!,"cargo.exe");
        if(id==ToolId.Npx && Selected(ToolId.Npm) is {} npm)
            return Path.Combine(Path.GetDirectoryName(npm.FullName)!,"npx.cmd");
        if(id is ToolId.Npm or ToolId.Npx && Selected(ToolId.Node) is {} node)
            return Path.Combine(Path.GetDirectoryName(node.FullName)!,id==ToolId.Npm?"npm.cmd":"npx.cmd");
        if(id==ToolId.Dart && Selected(ToolId.Flutter) is {} flutter)
            return Path.Combine(Path.GetDirectoryName(flutter.FullName)!,"cache","dart-sdk","bin","dart.exe");
        return null;
    }
}
public sealed record InstallHistory(Guid Operation,DateTimeOffset Started,ToolId Id,PlanAction Action,string Previous,
    string Requested,string Installed,string Source,string Proof,double Seconds,int? ExitCode,InstallStage Status,string Recovery)
{
    public override string ToString() => $"{Started.ToLocalTime():g}   {Id.Label()}   {Action}  {Requested}   ·   {Status}";
}
public sealed record PendingInstall(Guid Operation,DateTimeOffset Started,PlanAction Action,ToolId Id,InstallStage Stage,
    Guid Key,string Previous,string Requested,string Source,string? PreviousPath,string? PreviousFingerprint,
    string RuntimeRoot,long Revision,bool External=false);

// This is an overlay on the optional workstation inventory. No writes, merges or
// reservations in another tool's registry. Only one COG writer per Windows profile.
public sealed class InstallStore
{
    public string Root {get;}
    public string Cache {get;}
    public string State => Path.Combine(Root,"state");
    public string Inventory => Path.Combine(State,"installation.dpapi");
    string Journal => Path.Combine(State,"transaction.dpapi");
    string HistoryFile => Path.Combine(State,"installation-history.dpapi");
    public InstallStore(string? root=null,string? cache=null)
    {
        Root=Path.GetFullPath(root??LocalData.Root);
        Cache=cache??Path.Combine(Root,"downloads");
    }
    public IDisposable Acquire()
    {
        InstallFiles.DirectorySafe(State);
        string file=Path.Combine(State,"install.lock");
        InstallFiles.NoLink(file);
        try{return new FileStream(file,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException){throw new InvalidOperationException("Another COG window is managing this profile. Wait for it to finish and refresh.");}
    }
    static void Write<T>(string file,T record)
    {
        byte[] data=JsonSerializer.SerializeToUtf8Bytes(record);
        try{LocalData.AtomicWrite(file,Dpapi.Protect(data));}
        finally{CryptographicOperations.ZeroMemory(data);}
    }
    static T Read<T>(string file,Func<T> missing)
    {
        if(!File.Exists(file))return missing();
        InstallFiles.NoLink(file);
        if(new FileInfo(file).Length>12*1024*1024)throw new InvalidDataException("COG installation state is too large.");
        byte[] data=Dpapi.Unprotect(File.ReadAllBytes(file));
        try{return JsonSerializer.Deserialize<T>(data)??throw new InvalidDataException("Unreadable installation inventory.");}
        finally{CryptographicOperations.ZeroMemory(data);}
    }
    public InstallIndex Load()=>Load(Inventory);
    InstallIndex Load(string path)
    {
        var index=Read(path,()=>new InstallIndex { Location=Path.Combine(Root,"runtimes") });
        if(index.Schema!=1 || !Path.IsPathFullyQualified(index.Location) || index.Active.Any(p=>index.Selected(p.Key)==null))
            throw new InvalidDataException("Unknown or inconsistent installation inventory. Use Recovery.");
        foreach(var r in index.Versions)
        {
            if(!Path.IsPathFullyQualified(r.Directory) || Path.GetFileName(r.Directory)!=r.Key.ToString("N") ||
                Path.GetFileName(Path.GetDirectoryName(r.Directory))!=r.Id.ToString() || r.Entry.Length==0)
                throw new InvalidDataException("Invalid private installation record.");
            _=r.FullName;
        }
        return index;
    }
    internal void Save(InstallIndex index)
    {
        if(Load().Revision!=index.Revision)throw new InvalidOperationException("The installation plan is out of date. Refresh and retry.");
        if(File.Exists(Inventory))LocalData.AtomicWrite(Inventory+".previous",File.ReadAllBytes(Inventory));
        index.Revision++;
        Write(Inventory,index);
    }
    public void RestoreInventory()
    {
        using var guard=Acquire();
        string previous=Inventory+".previous";
        if(!File.Exists(previous))throw new InvalidOperationException("There is no earlier private inventory.");
        var prior=Load(previous);
        if(File.Exists(Inventory))File.Copy(Inventory,Inventory+"."+Guid.NewGuid().ToString("N")+".saved");
        prior.Revision=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Write(Inventory,prior);
    }
    public void Change(Action<InstallIndex> edit)
    {
        using var guard=Acquire();
        if(Pending()!=null)throw new InvalidOperationException("Review the interrupted operation before changing installation settings.");
        var index=Load();edit(index);Save(index);
    }
    public PendingInstall? Pending()=>Read<PendingInstall?>(Journal,()=>null);
    internal void Record(PendingInstall item)=>Write(Journal,item);
    internal void ClearPending(){if(File.Exists(Journal))File.Delete(Journal);}
    public InstallHistory[] History()=>Read<InstallHistory[]>(HistoryFile,()=>[]);
    internal void Append(InstallHistory record)
    {
        Write(HistoryFile,History().Where(h=>h.Operation!=record.Operation).Append(record).TakeLast(1000).ToArray());
    }
    public static string VersionPath(string location,ToolId id,Guid key)=>Path.Combine(location,id.ToString(),key.ToString("N"));
    public static string StagePath(string location,Guid key)=>Path.Combine(location,"staging",key.ToString("N"));
    public static string ReceiptPath(InstallReceipt r)=>Path.GetDirectoryName(r.Directory)!;
    public static string? Preferred(ToolId id)
    {
        try
        {
            var store=new InstallStore();
            if(!File.Exists(store.Inventory))return null;
            var path=store.Load().Executable(id);
            if(Discovery.ValidFile(path))return path;
        }
        catch{} // An unavailable private inventory never disables ordinary discovery.
        return null;
    }
    public static void SwitchLocation(string directory,InstallIndex index)
    {
        if(!Path.IsPathFullyQualified(directory) || directory.Length>140 || directory.Contains(';') || Path.GetPathRoot(directory)!.Length!=3)
            throw new InvalidOperationException("Choose a local folder up to 140 characters long without semicolons.");
        string dest=Path.Combine(Path.GetFullPath(directory),"COG-runtimes");
        if(File.Exists(dest) || Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any() &&
            !index.Versions.Any(r=>Discovery.Paths.Equals(Path.GetDirectoryName(ReceiptPath(r)),dest)))
            throw new InvalidOperationException("Choose a location with no unrelated COG-runtimes folder.");
        InstallFiles.DirectorySafe(dest);
        index.Location=dest;
    }
}
