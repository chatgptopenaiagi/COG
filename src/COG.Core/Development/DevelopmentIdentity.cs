using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Cog.DevelopmentSources;

namespace Cog;

public static class DevelopmentIdentity
{
    internal static bool RustupLink(string path)
    {
        try
        {
            string? parent=Path.GetDirectoryName(path);
            if(!SafeDirectory(parent))return false;
            var target=File.ResolveLinkTarget(path,false);
            string manager=Path.Combine(parent!,"rustup.exe");
            return target!=null && Discovery.Paths.Equals(target.FullName,manager) && SafeFile(manager);
        }
        catch{return false;}
    }
    static bool Regular(string path,string id)=>SafeFile(path) || DevelopmentCatalog.Get(id).Activation==ActivationKind.Rustup && RustupLink(path);
    public static async Task Recheck(DevelopmentTool tool,CancellationToken cancel)
    {
        if(!tool.ActiveAllowed || !Regular(tool.Path,tool.Id) || tool.Id=="android" && AndroidTools.Downloader(tool.Path))
            throw new InvalidOperationException(tool.Name+" needs identity verification or a fresh scan.");
        if(!Discovery.Paths.Equals(tool.Fingerprint,await InstallFiles.Hash(tool.Path,cancel)))
            throw new InvalidOperationException(tool.Name+" changed after the scan. Verify the current version before using it.");
    }
    public static async Task<DevelopmentTool> Approve(DevelopmentTool observed,CancellationToken cancel)
    {
        if(!observed.Available || observed.Fingerprint.Length!=64 || !Regular(observed.Path,observed.Id) ||
           !ValidMapping(observed.Id,observed.Path) || !Discovery.Paths.Equals(observed.Fingerprint,await InstallFiles.Hash(observed.Path,cancel)))
            throw new InvalidOperationException("The selected program needs a new scan or a supported entry point.");
        return observed with {Evidence=EvidenceKind.Approved,Level=VerificationLevel.Identification,Limitation="",Action=""};
    }
    static string Architecture(string file)
    {
        try
        {
            using var stream=File.OpenRead(file);
            using var reader=new PEReader(stream);
            if(reader.PEHeaders.CorHeader is {Flags:var flags} && flags.HasFlag(CorFlags.ILOnly) && !flags.HasFlag(CorFlags.Requires32Bit))return "MSIL";
            return reader.PEHeaders.CoffHeader.Machine switch
            {
                Machine.I386=>"x86",Machine.Amd64=>"x64",Machine.Arm64=>"arm64",Machine.ArmThumb2=>"arm",_=>""
            };
        }
        catch{return "";}
    }
    internal static bool Supported(string architecture)=>architecture switch
    {
        "x64"=>Tools.Platform is "x64" or "arm64", "arm64"=>Tools.Platform=="arm64", "arm"=>false,_=>true
    };
    public static bool Signed(string id,string path)
    {
        string[] names=id switch
        {
            "node"=>["OpenJS Foundation","Node.js Foundation"],"python" or "py"=>["Python Software Foundation"],
            "codex"=>["OpenAI, L.L.C.","OpenAI OpCo, LLC","OpenAI, LLC","OpenAI, Inc."],
            "git"=>["Johannes Schindelin","Open Source Developer, Johannes Schindelin","Open Source Developer, Johannes Schindelin (2)","The Git Development Community"],
            "gh"=>["GitHub, Inc."],"java" or "javac" or "jar"=>["Eclipse Foundation","Eclipse.org Foundation, Inc.","Eclipse Foundation, Inc.","Oracle America, Inc.","Microsoft Corporation"],
            "dotnet" or "msbuild"=>[".NET","Microsoft Corporation"],
            "nvidia-smi" or "nvcc"=>["NVIDIA Corporation"],"powershell" or "cl" or "link" or "lib" or "dumpbin" or
                "vs" or "vswhere" or "windows-sdk" or "wsl" or "sqlcmd" or "winget"=>["Microsoft Corporation","Microsoft Windows","Microsoft Windows Publisher"],
            "android" or "adb" or "emulator" or "studio" or "dart"=>["Google LLC"],"go"=>["Google LLC","Google LLC (Go)"],
            "cmake"=>["Kitware, Inc."],_=>[]
        };
        if(names.Length==0 || !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return false;
        try{WindowsTrust.Verify(path,names);return true;}catch{return false;}
    }
    static string ProductVersion(string file)
    {
        try
        {
            var info=FileVersionInfo.GetVersionInfo(file);
            return CleanVersion(info.ProductVersion??info.FileVersion??"");
        }
        catch{return "";}
    }
    static string ExtraVersion(string id,string path,string folder)
    {
        try
        {
            if(id is "codex" or "codex-acp" or "npm" or "npx" or "typescript")
            {
                string package=id switch{"codex"=>"@openai/codex","codex-acp"=>"@agentclientprotocol/codex-acp","typescript"=>"typescript",_=>"npm"};
                string metadata=Path.Combine(folder,"node_modules",package,"package.json");
                if(id=="codex" && Discovery.BinManifest(path) is {} bin)metadata=bin;
                if(!SafeFile(metadata,512*1024))return "";
                using var doc=JsonDocument.Parse(File.ReadAllBytes(metadata));
                if(doc.RootElement.GetProperty("name").GetString()==package)
                    return CleanVersion(doc.RootElement.GetProperty("version").GetString()??"");
            }
            if(id is "java" or "javac" or "jar")
            {
                string release=Path.Combine(Path.GetDirectoryName(folder)!,"release");
                if(SafeFile(release,131072))return CleanVersion(File.ReadLines(release).FirstOrDefault(s=>s.StartsWith("JAVA_VERSION="))??"");
            }
            if(id=="flutter")
            {
                string info=Path.Combine(folder,"cache","flutter.version.json");
                if(!SafeFile(info,131072))return "";
                using var doc=JsonDocument.Parse(File.ReadAllBytes(info));
                return CleanVersion(doc.RootElement.GetProperty("frameworkVersion").GetString()??"");
            }
            if(id=="dart")
            {
                foreach(string file in new[]{Path.Combine(folder,"cache","dart-sdk","version"),Path.Combine(Path.GetDirectoryName(folder)!,"version")})
                    if(SafeFile(file,512))return CleanVersion(File.ReadAllText(file));
            }
            if(id=="gradle")return CleanVersion(Path.GetFileName(Path.GetDirectoryName(folder))??"");
        }
        catch{}
        return "";
    }
    static string TypeOf(SourceHint hint,string folder)
    {
        string path=hint.Path.ToLowerInvariant();
        if(hint.Variant!="")return hint.Variant;
        if(hint.Id=="python")
        {
            if(SafeFile(Path.Combine(Path.GetDirectoryName(folder)??folder,"pyvenv.cfg")))return "Virtual environment";
            if(SafeDirectory(Path.Combine(folder,"conda-meta")))return "Conda";
            return "System Python";
        }
        if(hint.Id is "java" or "javac" or "jar")
            return path.Contains(@"\jbr\") || path.Contains(@"\android studio\")?"IDE bundled":path.Contains("adoptium")?"Temurin":"JDK / JVM";
        if(path.Contains(@"\ndk\"))return "NDK host tool";
        if(DevelopmentDiscovery.FindVsRoot(hint.Path) is {} vs)
        {
            string suffix=hint.Id is "cl" or "link" or "lib" or "dumpbin"?" • "+Path.GetFileName(folder):"";
            return Path.GetFileName(vs)+suffix;
        }
        if(path.Contains(@"\flutter\"))return "Flutter";
        if(hint.Id=="browser")return Path.GetFileNameWithoutExtension(hint.Path);
        if(hint.Id=="codex")return Discovery.Classify(hint.Path,"")?.Channel.ToString()??"";
        return "";
    }
    static Ownership Owner(SourceHint hint)
    {
        if(hint.Owner!=Ownership.Unknown)return hint.Owner;
        string path=hint.Path;
        if(path.Contains(@"\WinGet\",StringComparison.OrdinalIgnoreCase) || path.Contains(@"\npm\",StringComparison.OrdinalIgnoreCase) ||
           path.Contains(@"\WindowsApps\",StringComparison.OrdinalIgnoreCase))return Ownership.PackageManager;
        if(new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.Windows}
           .Any(s=>path.StartsWith(Environment.GetFolderPath(s)+"\\",StringComparison.OrdinalIgnoreCase)))return Ownership.SystemManaged;
        return Ownership.UserManaged;
    }
    internal static async Task<DevelopmentTool> Observe(SourceHint h,DevelopmentTool? previous,InstallIndex index,ScanMode mode,CancellationToken cancel)
    {
        string id=h.Id,path=h.Path,folder=Path.GetDirectoryName(path)??path,ext=Path.GetExtension(path).ToLowerInvariant();
        var spec=DevelopmentCatalog.Get(id);
        string root=h.Root!=""?h.Root:Path.GetFileName(folder).ToLowerInvariant() is "bin" or "scripts"?
            Path.GetDirectoryName(folder)??folder:folder;
        string sdk=h.Sdk??(spec.Activation is ActivationKind.Android or ActivationKind.Ndk?AndroidInventory.RootOf(path):null)??"";
        var tool=new DevelopmentTool
        {
            Id=id,Key=DevelopmentTool.Identity(id,path),Path=path,Source=h.Origin,Root=root,Sdk=sdk,Version=h.Version,Package=h.Package,
            Owner=Owner(h),Preferred=h.Chosen,Checked=DateTimeOffset.UtcNow,Level=VerificationLevel.Discovery,
            Condition=h.Condition??ToolCondition.Available,Limitation=h.Limitation,Action=h.Action,Variant=h.Variant,Architectures=h.Platforms??[]
        };
        try
        {
            cancel.ThrowIfCancellationRequested();
            if(!Regular(path,id))
            {
                if(h.Condition==ToolCondition.Incomplete && SafeDirectory(path))return tool;
                return tool with {Condition=ToolCondition.Missing,Level=VerificationLevel.Untested,Version=previous?.Version??h.Version,
                    Limitation="The selected file is missing, inaccessible or linked.",Action="Rescan the installation folder or select a working alternative."};
            }
            if(id=="android" && AndroidTools.Downloader(path))
                return tool with {Condition=ToolCondition.Disabled,Variant="Android downloader",Evidence=EvidenceKind.Metadata,
                    Limitation="This launcher can download another program even during a version check.",
                    Action="Use a full, verified Android CLI. The original launcher is left in place."};
            string variant=TypeOf(h,folder);
            string version=h.Version!=""?h.Version:ExtraVersion(id,path,folder);
            bool native=ext is ".exe" or ".dll";
            var fs=new FileInfo(path);
            long length=fs.Length;
            bool reused=previous!=null && previous.Length==length && previous.LastWriteUtc==fs.LastWriteTimeUtc && previous.Fingerprint!="";
            bool executable=(native || ext is ".ps1" or ".cmd" or ".bat" or ".js" or ".cjs" or ".mjs") && ext!=".dll";
            string arch=native?Architecture(path):executable?"Script":"";
            bool identity=ValidMapping(id,path) || h.Owner==Ownership.CogManaged && h.Hash.Length==64;
            bool digestible=executable || h.Hash.Length==64 && spec.Activation==ActivationKind.Metadata;
            string fingerprint=mode==ScanMode.Quick && reused && h.Hash==""?previous!.Fingerprint:
                digestible && identity && length<=1_073_741_824L?await InstallFiles.Hash(path,cancel):"";
            if(id=="powershell" && Discovery.Paths.Equals(Path.GetFileName(path),"powershell.exe"))
            {
                version="5.1";variant="Windows PowerShell";
            }
            if(version=="" && native)version=ProductVersion(path);
            if(id=="powershell" && Regex.IsMatch(version,@"^\d+\.\d+\.\d+\.0$"))version=version[..^2];
            bool trusted=h.Hash.Length==64 && Discovery.Paths.Equals(h.Hash,fingerprint);
            bool same=previous?.Fingerprint==fingerprint && fingerprint!="";
            bool changed=h.Hash!="" && !trusted || previous?.Fingerprint is {Length:>0} && !same && !trusted;
            var proof=trusted?(h.Owner==Ownership.CogManaged?EvidenceKind.ManagedDigest:EvidenceKind.RegisteredDigest):
                index.Reviewed.TryGetValue(tool.Key,out var approved) && approved==fingerprint && fingerprint.Length==64?EvidenceKind.Approved:
                same && previous?.Evidence==EvidenceKind.Approved?EvidenceKind.Approved:
                same && h.Hash=="" && mode is ScanMode.Quick or ScanMode.Custom && previous!.Evidence>=EvidenceKind.RegisteredDigest?previous.Evidence:
                identity && executable && !changed && Signed(id,path)?EvidenceKind.SignedPublisher:
                identity && executable && !changed && spec.Product is ToolId.Codex or ToolId.Acp or ToolId.Npm or ToolId.Npx &&
                    LauncherIdentity.CanProbe(spec.Product.Value,path,index)?EvidenceKind.PackageEntry:
                version!=""?EvidenceKind.Metadata:EvidenceKind.Located;
            if(changed && previous?.Evidence==EvidenceKind.Approved && same && h.Owner!=Ownership.CogManaged)changed=false;
            bool kept=same && previous!.Level>=VerificationLevel.Execution && previous.Available && !changed && h.Condition==null &&
                previous.Evidence>=EvidenceKind.RegisteredDigest && proof>=EvidenceKind.RegisteredDigest;
            if(kept && previous!.Version!="")version=previous.Version;
            var condition=kept?previous!.Condition:tool.Condition;
            if(!kept && id is "app-server" or "mcp" && condition==ToolCondition.Available)condition=ToolCondition.Untested;
            string limitation=kept?previous!.Limitation:tool.Limitation;
            string action=tool.Action;
            if(changed)
            {
                if(h.Owner==Ownership.CogManaged){condition=ToolCondition.Damaged;action="Repair this private installation.";}
                else {condition=ToolCondition.Untested;action="Review this program's source and fingerprint before approving its use.";}
                limitation="The file differs from its recorded fingerprint. Previous results no longer apply.";
                if(native)version=ProductVersion(path);
            }
            if(executable && native && (arch=="" || !Supported(arch)))
            {
                condition=arch==""?ToolCondition.Damaged:ToolCondition.Incompatible;
                limitation=arch==""?"The file is not a readable Windows executable.":"The executable architecture is incompatible with this host.";
                action="Select a Windows executable for this architecture, or repair its package.";
            }
            string available=spec.Product is {} product?index.Available.GetValueOrDefault(product,""):"";
            return tool with
            {
                Version=version,Variant=variant,Architecture=arch,Length=length,LastWriteUtc=fs.LastWriteTimeUtc,
                Evidence=proof,Fingerprint=fingerprint,Condition=condition,Limitation=limitation,Action=action,
                Level=kept?previous!.Level:proof>=EvidenceKind.RegisteredDigest && version!=""?VerificationLevel.Identification:VerificationLevel.Discovery,
                LastExitCode=kept?previous!.LastExitCode:null,LastTest=kept?previous!.LastTest:"",LastSuccess=kept?previous!.LastSuccess:null,
                Capabilities=kept?previous!.Capabilities:[],Architectures=kept?previous!.Architectures:tool.Architectures,
                VerifiedInputs=kept?previous!.VerifiedInputs:[],
                Update=available!="" && Tools.Newer(available,version)?available:""
            };
        }
        catch(OperationCanceledException){throw;}
        catch{return tool with {Condition=ToolCondition.ExternalLimitation,Limitation="File metadata could not be read.",Action="Check access, then rescan."};}
    }
}
