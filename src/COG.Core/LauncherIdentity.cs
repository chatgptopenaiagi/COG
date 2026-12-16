using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cog;

// Passive discovery returns all candidates. Starting a program automatically needs
// independent provenance. A matching file name, registry hint or version string
// alone is insufficient. An explicit file choice can authorize a different layout.
public static class LauncherIdentity
{
    static string Programs=>Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    static string Roaming=>Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static string Local=>Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public const string Review="Located but not started. Review the source and choose this executable in Installation Center to authorize its version check.";
    sealed record GlobalPackage(string Folder,string Version,string Entry,string Digest);
    static volatile GlobalPackage? npmGlobal;
    // Nonstandard npm roots must agree across independent queries made through
    // the selected npm installation. Remember only the observed public entry.
    internal static void RecordGlobal(string prefix,string root,string version)
    {
        try
        {
            if(!DevelopmentSources.SafeDirectory(prefix) || !DevelopmentSources.SafeDirectory(root))return;
            string folder=Path.TrimEndingDirectorySeparator(Path.GetFullPath(prefix));
            if(!Discovery.Paths.Equals(Path.Combine(folder,"node_modules"),Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))))return;
            var manifest=Path.Combine(root,"@openai","codex","package.json");
            if(!DevelopmentSources.SafeFile(manifest,128000) || Discovery.Package(manifest) is not {} module ||
                module.Version!=version || !DevelopmentSources.SafeFile(module.Bin,16L<<20))return;
            npmGlobal=new(folder,version,module.Bin,Digest(module.Bin));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException){}
    }
    public static string Digest(string path)
    {
        if(!DevelopmentSources.SafeFile(path,1L<<30) && !DevelopmentIdentity.RustupLink(path))
            throw new InvalidDataException("Choose a local file without symbolic links.");
        using var stream=File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
    public static string Provider(ToolId id)=>id switch
    {
        ToolId.Codex=>"codex",ToolId.Acp=>"codex-acp",ToolId.GitHub=>"gh",ToolId.Rust=>"rustc",
        ToolId.BuildTools=>"msbuild",ToolId.Llvm=>"clang",_=>id.ToString().ToLowerInvariant()
    };
    public static bool Alias(string path,string name)
    {
        try
        {
            string target=Path.Combine(Local,"Microsoft","WindowsApps",name);
            return Discovery.Paths.Equals(path,target) && File.Exists(target) &&
                File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint);
        }
        catch{return false;}
    }
    public static bool IsTerminal(string path)
    {
        if(Alias(path,"wt.exe"))return true;
        try
        {
            if(!DevelopmentSources.SafeFile(path))return false;
            WindowsTrust.Verify(path,"Microsoft Corporation","Microsoft Windows");
            return FileVersionInfo.GetVersionInfo(path).ProductName?.Contains("Terminal",StringComparison.OrdinalIgnoreCase)==true;
        }
        catch{return false;}
    }
    internal static bool Matches(InstallIndex index,ToolId id,string path)
    {
        string key=DevelopmentTool.Identity(Provider(id),path);
        foreach(var receipt in index.Versions)
        {
            if(receipt.Id==id && Discovery.Paths.Equals(path,receipt.FullName))
                return Discovery.Paths.Equals(receipt.Fingerprint,Digest(path));
            if(!path.StartsWith(receipt.Directory+"\\",StringComparison.OrdinalIgnoreCase))continue;
            return receipt.Companions.TryGetValue(Path.GetRelativePath(receipt.Directory,path),out var expected) &&
                Discovery.Paths.Equals(expected,Digest(path));
        }
        return index.Reviewed.TryGetValue(key,out var hash) && Discovery.Paths.Equals(hash,Digest(path));
    }
    public static void ReviewFile(InstallIndex index,ToolId id,string path,string hash,bool select)
    {
        if(UnderManagedTree(index,path))
            throw new InvalidOperationException("Use Verify or Restore in Installation Center for files inside a managed version.");
        if(hash!=Digest(path))throw new InvalidOperationException("The selected file changed during verification. Review it again.");
        index.Reviewed[DevelopmentTool.Identity(Provider(id),path)]=hash;
        if(select){index.Active.Remove(id);index.External[id]=path;}
    }
    static bool UnderManagedTree(InstallIndex index,string path)=>index.Versions.Any(v=>
        path.StartsWith(v.Directory+"\\",StringComparison.OrdinalIgnoreCase));
    public static bool CanProbe(ToolId id,string? path,InstallIndex? index=null)
    {
        try
        {
            if(!Discovery.ValidFile(path) || !DevelopmentSources.LocalPath(path))return false;
            string file=Path.GetFullPath(path!);
            if(id==ToolId.Android && AndroidTools.Downloader(file))return false;
            if(id==ToolId.PowerShell && (Discovery.Paths.Equals(file,Processes.WindowsPowerShell) || Alias(file,"pwsh.exe")))return true;
            if(index==null)
            {
                try{index=new InstallStore().Load();}catch{} // Other discovery still works after a damaged private inventory.
            }
            if(index!=null)
            {
                if(Matches(index,id,file))return true;
                if(UnderManagedTree(index,file))return false;
            }
            if(id==ToolId.Codex && !file.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || id is ToolId.Npm or ToolId.Npx or ToolId.Acp)
                return NpmEntry(id,file);
            string provider=Provider(id);
            if(!DevelopmentSources.ValidMapping(provider,file))return false;
            if(!DevelopmentSources.SafeFile(file) && id!=ToolId.Codex)return false;
            if(DevelopmentIdentity.Signed(provider,file))
            {
                var info=FileVersionInfo.GetVersionInfo(file);
                if(id==ToolId.PowerShell)return string.Equals(info.ProductName,"PowerShell",StringComparison.OrdinalIgnoreCase);
                if(id is ToolId.Node or ToolId.Git or ToolId.GitHub or ToolId.Python && !string.IsNullOrEmpty(info.OriginalFilename))
                    return Discovery.Paths.Equals(info.OriginalFilename,SetupInspection.FileName(id));
                return true;
            }
            return false;
        }
        catch{return false;}
    }
    // A cached result describes a past check. Refresh provenance before each
    // new operation, including after a confirmation dialog. A project may
    // explicitly authorize a different file through its own pinned digest.
    public static bool Approved(ToolId id,string path,ScopedEnvironment? scope=null)
    {
        var tool=scope?.Tools.FirstOrDefault(t=>t.Id==Provider(id) && Discovery.Paths.Equals(t.Path,path));
        if(tool==null)return CanProbe(id,path);
        try{return tool.ActiveAllowed && Discovery.Paths.Equals(tool.Fingerprint,Digest(path));}
        catch{return false;}
    }
    public static Settings CheckedSelection(Settings source,ScopedEnvironment? scope=null)
    {
        var copy=source.Snapshot();
        if(!Approved(ToolId.Codex,copy.CodexPath,scope) ||
            copy.LauncherNode!=null && !Approved(ToolId.Node,copy.LauncherNode,scope))
            throw new InvalidOperationException("The selected Codex launcher or runtime needs review. Verify it in Installation Center.");
        // A missing or replaced optional shell cannot disable a native launch.
        // Script probes can still select a trusted system shell.
        if(copy.PowerShellPath!="" && !Approved(ToolId.PowerShell,copy.PowerShellPath,scope))copy.PowerShellPath="";
        return copy;
    }
    // npm shims prefer an adjacent node.exe. A PATH prepend cannot override
    // that branch, so reject an unknown sibling even if PATH also has Node.
    internal static string WrapperNode(string wrapper,string? selected=null)
    {
        string adjacent=Path.Combine(Path.GetDirectoryName(wrapper)!,"node.exe");
        if(File.Exists(adjacent))
        {
            if(selected!=null && !Discovery.Paths.Equals(selected,adjacent))
                throw new InvalidOperationException("This launcher uses the Node.js version beside it. Select its runtime or the direct package entry.");
            if(selected==null && !CanProbe(ToolId.Node,adjacent))
                throw new InvalidOperationException("Review the Node.js executable beside this launcher.");
            return adjacent;
        }
        return selected??Discovery.NodePath()??throw new InvalidOperationException("Select a working Node.js runtime in Installation Center.");
    }
    static bool NpmEntry(ToolId id,string file)
    {
        if(!DevelopmentSources.SafeFile(file,1_048_576))return false;
        string folder=Path.GetDirectoryName(file)!;
        bool direct=Path.GetExtension(file).ToLowerInvariant() is ".js" or ".mjs" or ".cjs";
        string name=id switch {ToolId.Npm=>"npm",ToolId.Npx=>"npx",ToolId.Acp=>"codex-acp",_=>"codex"};
        if(!direct && (!Discovery.Paths.Equals(name,Path.GetFileNameWithoutExtension(file)) ||
            Path.GetExtension(file).ToLowerInvariant() is not (".cmd" or ".ps1")))return false;
        string module=id switch {ToolId.Acp=>"@agentclientprotocol/codex-acp",ToolId.Codex=>"@openai/codex",_=>"npm"};
        if(direct)
        {
            if(id!=ToolId.Codex || Discovery.BinManifest(file) is not {} bin)return false;
            folder=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(bin)!,"..","..",".."));
        }
        var registration=npmGlobal;
        bool standard=new[]{Path.Combine(Programs,"nodejs"),Path.Combine(Roaming,"npm")}.Contains(folder,Discovery.Paths);
        if(!standard && (id!=ToolId.Codex || registration==null || !Discovery.Paths.Equals(folder,registration.Folder)))return false;
        string location=Path.GetFullPath(Path.Combine(folder,"node_modules",module));
        string manifest=Path.Combine(location,"package.json");
        if(!DevelopmentSources.SafeFile(manifest,524288))return false;
        using var doc=JsonDocument.Parse(File.ReadAllBytes(manifest));
        var root=doc.RootElement;
        if(root.GetProperty("name").GetString()!=module || !Regex.IsMatch(root.GetProperty("version").GetString()??"",@"^\d+\.\d+\.\d+"))return false;
        var mapping=root.GetProperty("bin");
        string relative=(mapping.ValueKind==JsonValueKind.String?mapping:mapping.GetProperty(name)).GetString()!;
        string entry=Path.GetFullPath(Path.Combine(location,relative));
        if(!entry.StartsWith(location+"\\",StringComparison.OrdinalIgnoreCase) || !DevelopmentSources.SafeFile(entry,16L<<20))return false;
        if(!standard && (registration!.Version!=root.GetProperty("version").GetString() ||
            !Discovery.Paths.Equals(registration.Entry,entry) || Digest(entry)!=registration.Digest))return false;
        string node=Path.Combine(folder,"node.exe");
        if(File.Exists(node)?!CanProbe(ToolId.Node,node):Discovery.NodePath()==null)return false;
        if(direct)return Discovery.Paths.Equals(entry,file);
        if(id is ToolId.Npm or ToolId.Npx)
        {
            // npm ships copies of its own wrappers in bin. A different root
            // script must be reviewed, even if it mentions the right target.
            string original=Path.Combine(location,"bin",Path.GetFileName(file));
            if(DevelopmentSources.SafeFile(original,1_048_576) && Digest(original)==Digest(file))return true;
        }
        return IsGeneratedShim(File.ReadAllText(file),Path.GetRelativePath(folder,entry),Path.GetExtension(file));
    }
    // Accept the complete known cmd-shim template, independent of the CLI
    // version and declared target. If npm changes the template, discovery
    // can still run the declared bin via a verified Node executable.
    public static bool IsGeneratedShim(string content,string target,string extension)
    {
        target=target.Replace('\\','/');
        if(!Regex.IsMatch(target,@"\Anode_modules/(?:@[\w-]+/)?[\w-]+/(?:[\w.-]+/)*[\w.-]+\.[cm]?js\z",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking) ||
            target.Split('/').Any(s=>s is "." or ".."))return false;
        string normalized=content.Replace('\\','/').Replace("\r\n","\n").TrimEnd('\n');
        if(!normalized.Contains(target,StringComparison.Ordinal) || normalized.Contains("ENTRY",StringComparison.Ordinal))return false;
        string canonical=normalized.Replace(target,"ENTRY",StringComparison.Ordinal);
        string hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return extension.ToLowerInvariant() switch
        {
            ".cmd"=>hash=="4a7b315594083c0ac1992c76e15b9016ed87d0dfd19fd19636973048c4412e79",
            ".ps1"=>hash=="8ad3a602cbe29d02d34af23de3ad850c2237ce2fe3348731592d982093879df4",
            _=>false
        };
    }
    public static string? Known(ToolId id)
    {
        string? configured=InstallStore.Preferred(id);
        if(configured!=null && CanProbe(id,configured))return configured;
        if(LocalData.PrivateTools)return null;
        return SetupInspection.Locations(id).Where(Discovery.ValidFile).Distinct(Discovery.Paths).FirstOrDefault(p=>CanProbe(id,p));
    }
}
