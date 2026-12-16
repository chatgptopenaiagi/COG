using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace Cog;

public sealed record InstrumentRow(string Name, string Version, string Path, InstrumentState State,
    string Activation, string Architecture, string Limitation, DateTimeOffset Verified)
{
    public string Time => Verified.ToLocalTime().ToString("g");
    public string Detail => $"{Name}    {Version}    {State}\n{Path}\nActivation   {Activation}\nArchitecture   {Architecture}\nChecked   {Time}\n{Limitation}";
}
public sealed record RegistryEntry(string Path,string Version,string Profile="",string Architectures="",
    string Hash="",string Status="",DateTimeOffset? Date=null)
{
    public bool Matches(string path)
    {
        try
        {
            if(!Discovery.Paths.Equals(path,Path) || Hash.Length!=64 || !File.Exists(path) ||
               !new[]{".exe",".bat",".cmd",".ps1"}.Contains(System.IO.Path.GetExtension(path),Discovery.Paths))return false;
            var file=new FileInfo(path);
            if(file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                if(file.ResolveLinkTarget(true) is not FileInfo target ||
                    !Discovery.Paths.Equals(target.DirectoryName,file.DirectoryName) ||
                    !Discovery.Paths.Equals(target.Extension,file.Extension))return false;
                file=target;
            }
            if(file.Length>128_000_000)return false;
            using var stream=File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).Equals(Hash,StringComparison.OrdinalIgnoreCase);
        }
        catch{return false;}
    }
}
public sealed record InstrumentRegistry(InstrumentState State,string Note,Dictionary<string,RegistryEntry> Entries)
{
    public static string Key(string value)=>Regex.Replace(value.ToLowerInvariant(),@"[^a-z0-9+]","");
    static string SafeVersion(string? v) => v!=null && Regex.IsMatch(v,@"^\d+(\.\d+){1,4}([+-][a-zA-Z\d.]{1,14})?$") ? v : "";
    public static InstrumentRegistry Read(string home,string file)
    {
        if(file is not ("android-sdk.json" or "universal-development-infrastructure.json")) throw new ArgumentException();
        var result=new Dictionary<string,RegistryEntry>(StringComparer.OrdinalIgnoreCase);
        var path=Path.Combine(home,"instruments",file);
        if (!File.Exists(path)) return new(InstrumentState.UNAVAILABLE,"Optional registry absent",result);
        try
        {
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(input.Length>2_000_000) throw new InvalidDataException();
            byte[] data=new byte[input.Length];input.ReadExactly(data);
            using var doc=JsonDocument.Parse(data.AsMemory(data.AsSpan().StartsWith(new byte[]{239,187,191})?3:0),new JsonDocumentOptions {MaxDepth=32});
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object) throw new InvalidDataException();
            if(root.TryGetProperty("schema_version",out var schema) && schema.ToString()!="1")throw new InvalidDataException();
            static string? ReadValue(JsonElement node,params string[] names)
            {
                foreach(var name in names) if(node.TryGetProperty(name,out var v) && v.ValueKind==JsonValueKind.String) return v.GetString();
                return null;
            }
            void Add(string? name,string? location,string? version)
            {
                if(name==null || name.Length>80 || string.IsNullOrWhiteSpace(location) || location.Length>1024 ||
                    !Path.IsPathFullyQualified(location) || location.StartsWith(@"\\") || location.Any(char.IsControl)) return;
                result[Key(name)]=new(Path.GetFullPath(location),SafeVersion(version));
            }
            void Object(string? name,JsonElement value)
            {
                if(value.ValueKind!=JsonValueKind.Object)return;
                string? key=name??ReadValue(value,"id","name","instrument","tool");
                if(key==null || !Regex.IsMatch(key,@"^[a-zA-Z0-9._+ -]{1,64}$"))return;
                Add(key,ReadValue(value,"executable_path","path","installation_path","executable","home","root","installation_root"),
                    ReadValue(value,"verified_version","version","installed_version"));
                if(!result.TryGetValue(Key(key),out var entry))return;
                string architectures="";
                if(value.TryGetProperty("supported_architectures",out var targets) && targets.ValueKind==JsonValueKind.Array)
                    architectures=string.Join(", ",targets.EnumerateArray().Where(a=>a.ValueKind==JsonValueKind.String)
                        .Select(a=>a.GetString()??"").Where(s=>Regex.IsMatch(s,@"^[\w(). /+-]{1,80}$")).Take(12));
                string profile=ReadValue(value,"activation_profile")??"";
                string digest=ReadValue(value,"executable_sha256")??"";
                result[Key(key)]=entry with {
                    Profile=Regex.IsMatch(profile,@"^[\w-]{1,32}$")?profile:"",
                    Architectures=architectures,
                    Hash=Regex.IsMatch(digest,@"^[0-9a-fA-F]{64}$")?digest:"",
                    Status=ReadValue(value,"verification_status")=="VERIFIED"?"VERIFIED":"UNVERIFIED",
                    Date=DateTimeOffset.TryParse(ReadValue(value,"verification_date"),out var date)?date:null};
            }
            foreach(var pair in root.EnumerateObject().Take(512))
            {
                if(pair.Name.EndsWith("_path") || pair.Name is "android_home" or "java_home")
                {
                    string key=pair.Name[..^5];
                    Add(key,ReadValue(root,pair.Name),ReadValue(root,key+"_version"));
                }
                if(pair.Name is "instruments" or "tools" or "installations")
                {
                    if(pair.Value.ValueKind==JsonValueKind.Array)
                        foreach(var item in pair.Value.EnumerateArray().Take(512)) Object(null,item);
                    else if(pair.Value.ValueKind==JsonValueKind.Object)
                        foreach(var item in pair.Value.EnumerateObject().Take(512)) Object(item.Name,item.Value);
                }
                else if(file=="android-sdk.json") Object(pair.Name,pair.Value);
            }
            if(result.Count==0) throw new InvalidDataException();
            var reported=ReadValue(root,"verification_timestamp","verified_at","generated_utc");
            string when=DateTimeOffset.TryParse(reported,out var stamp)?" • reported "+stamp.ToLocalTime().ToString("g"):"";
            return new(InstrumentState.AVAILABLE,$"{result.Count} location hints"+when,result);
        }
        catch {return new(InstrumentState.DEGRADED,"Unreadable or unrecognized registry. File left untouched.",[]);}
    }
}

public sealed record InfrastructureReport(InstrumentRow[] Rows, InstrumentRegistry Android,InstrumentRegistry Universal);
public static class Infrastructure
{
    static string Version(string text)
    {
        var m=Regex.Match(text,@"(?<!\d)\d{1,5}\.\d{1,6}(?:\.\d{1,10}){0,3}");
        return m.Success ? m.Value : "";
    }
    static string Architecture(string file)
    {
        if(!file.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) return "Not reported";
        try
        {
            using var stream=File.OpenRead(file); using var pe=new PEReader(stream);
            return pe.PEHeaders.CoffHeader.Machine switch { Machine.Amd64=>"x64",Machine.I386=>"x86 / managed",Machine.Arm64=>"ARM64",_=>"Other" };
        }
        catch{return "Unknown";}
    }
    static string Revision(string folder)
    {
        try
        {
            string file=Path.Combine(folder,"source.properties");
            if(!File.Exists(file) || new FileInfo(file).Length>32000) return "";
            return Version(File.ReadLines(file).FirstOrDefault(l=>l.StartsWith("Pkg.Revision"))??"");
        }
        catch {return "";}
    }
    public static async Task<InstrumentRow> Probe(string name,string? path,CancellationToken token,params string[] args)
    {
        var now=DateTimeOffset.UtcNow;
        if(!Discovery.ValidFile(path)) return new(name,"—","",InstrumentState.UNAVAILABLE,"Check PATH or registry","—","No matching executable.",now);
        var product=name switch
        {
            "Git"=>ToolId.Git,"GitHub CLI"=>ToolId.GitHub,"Node.js"=>ToolId.Node,"NPM"=>ToolId.Npm,
            "Python"=>ToolId.Python,"Java"=>ToolId.Java,_=>(ToolId?)null
        };
        bool safe=product is {} id?LauncherIdentity.CanProbe(id,path):DevelopmentSources.SafeFile(path) &&
            DevelopmentSources.Ids(path!).Any(provider=>DevelopmentIdentity.Signed(provider,path!));
        if(!safe)return new(name,"—",path!,InstrumentState.DEGRADED,"Review in Development",Architecture(path!),
            "Location only. Review this program on the Tools page before running it.",now);
        var lines=await Discovery.Query(path!,token,args);
        string version=Version(string.Join("\n",lines));
        if(name=="CUDA" && Regex.Match(string.Join(" ",lines),@"\bV(\d+\.\d+\.\d+)") is {Success:true} cuda)version=cuda.Groups[1].Value;
        return new(name,version==""?"—":version,path!,version==""?InstrumentState.DEGRADED:InstrumentState.AVAILABLE,
            Discovery.OnPath(Path.GetFileName(path!)).Contains(path!,Discovery.Paths)?"On PATH":"Use the absolute path",Architecture(path!),
            version==""?"Version probe unavailable.":"Verified version response. Project environments can override it.",now);
    }
    public static async Task<InfrastructureReport> Inspect(string home,CancellationToken token)
    {
        var android=InstrumentRegistry.Read(home,"android-sdk.json");
        var universal=InstrumentRegistry.Read(home,"universal-development-infrastructure.json");
        var rows=new List<InstrumentRow>();
        RegistryEntry? Hint(params string[] names)
        {
            foreach(var key in names.Select(InstrumentRegistry.Key))
                foreach(var r in new[]{universal,android}) if(r.Entries.TryGetValue(key,out var item)) return item;
            return null;
        }
        void Add(string name,string? path,string? version,string activation,string notice,string? arch=null,bool verified=true)
        {
            token.ThrowIfCancellationRequested();
            bool present=Discovery.ValidFile(path)||Directory.Exists(path);
            rows.Add(new(name,string.IsNullOrEmpty(version)?"—":version,path??"",
                !present?InstrumentState.UNAVAILABLE:verified && !string.IsNullOrEmpty(version)?InstrumentState.AVAILABLE:InstrumentState.DEGRADED,
                activation,arch??Architecture(path??""),present?notice:"No matching local installation found. "+notice,DateTimeOffset.UtcNow));
        }
        string? Find(string key,string file,params string?[] more)
        {
            string? hint=Hint(key,Path.GetFileNameWithoutExtension(file))?.Path;
            if (Directory.Exists(hint)) hint=Path.Combine(hint,file);
            return Discovery.OnPath(file).Concat(more).Append(hint).FirstOrDefault(Discovery.ValidFile);
        }
        static string? Product(string? path)
        {
            try{return Version(FileVersionInfo.GetVersionInfo(path!).ProductVersion??"");}catch{return null;}
        }
        // Never start programs from a registry. These are untrusted location hints.
        void Listed(string key,string file,string guidance,params string?[] alternatives)
        {
            string? path=Find(key,file,alternatives);
            var hint=Hint(key,Path.GetFileNameWithoutExtension(file));
            string? version=Product(path);
            bool verified=!string.IsNullOrWhiteSpace(version);
            if(!verified && Discovery.Paths.Equals(path,hint?.Path))version=hint?.Version;
            Add(key,path,version,guidance,verified?"Version resource verified.":"File check only. Any version shown is a registry hint.",verified:verified);
        }
        var tasks=new List<Task<InstrumentRow>>();
        void Live(string key,string file,params string[] args)
        {
            string? path=Discovery.OnPath(file).FirstOrDefault();
            if(path!=null) tasks.Add(Probe(key,path,token,args)); else Listed(key,file,"Activate the project toolchain or use the absolute path.");
        }
        Live("Python","python.exe","--version");
        Live("Java","java.exe","-version");
        Live("ADB","adb.exe","version");
        Live("CUDA","nvcc.exe","--version");
        Live("NVIDIA GPU","nvidia-smi.exe","--query-gpu=driver_version","--format=csv,noheader");
        string user=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string conda=Path.Combine(user,"anaconda3");
        var condaExe=Find("Anaconda","conda.exe",Path.Combine(conda,"Scripts","conda.exe"));
        if(condaExe!=null && (Discovery.OnPath("conda.exe").Contains(condaExe,Discovery.Paths) || Discovery.Paths.Equals(condaExe,Path.Combine(conda,"Scripts","conda.exe"))))
            tasks.Add(Probe("Anaconda",condaExe,token,"--version"));
        else Listed("Anaconda","conda.exe","Use Anaconda Prompt or activate the chosen environment.");
        string? sdk=new[]{Environment.GetEnvironmentVariable("ANDROID_HOME"),Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),Hint("androidsdk","android")?.Path,
            android.Entries.GetValueOrDefault("android")?.Path,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Android","Sdk")}.FirstOrDefault(Directory.Exists);
        string androidRoot=sdk??"";
        string tools=Path.Combine(androidRoot,"cmdline-tools","latest");
        string cliVersion=Revision(tools);
        Add("Android SDK",sdk,cliVersion,"ANDROID_HOME or project SDK selection","Version is the selected command-line tools revision. Platforms are project-specific.","Multi-target",cliVersion!="");
        Listed("Android CLI","android.exe","Use the SDK command-line tools directory.",Path.Combine(tools,"bin","android.exe"));
        string emulator=Path.Combine(androidRoot,"emulator");
        Add("Android Emulator",Find("emulator","emulator.exe",Path.Combine(emulator,"emulator.exe")),Revision(emulator),
            "Use an existing AVD.","Version from local package metadata. No AVD started.");
        string? ndk=Environment.GetEnvironmentVariable("ANDROID_NDK_HOME");
        if(!Directory.Exists(ndk) && Directory.Exists(Path.Combine(androidRoot,"ndk")))
            ndk=Directory.EnumerateDirectories(Path.Combine(androidRoot,"ndk")).OrderByDescending(d=>Discovery.ParseVersion(Path.GetFileName(d))).FirstOrDefault();
        ndk??=Hint("androidndk","ndk")?.Path;
        Add("Android NDK",ndk,Revision(ndk??""),"Use the project-pinned NDK.","Shows the active or newest visible SDK package.","Project ABI selection");
        string? flutter=Find("Flutter","flutter.bat");
        string flutterVersion="",dartVersion="";
        try
        {
            var json=Path.Combine(Path.GetDirectoryName(flutter!)!,"cache","flutter.version.json");
            if(new FileInfo(json).Length<64_000)
            {
                using var doc=JsonDocument.Parse(File.ReadAllBytes(json));
                flutterVersion=Version(doc.RootElement.GetProperty("frameworkVersion").GetString()??"");
                dartVersion=Version(doc.RootElement.GetProperty("dartSdkVersion").GetString()??"");
            }
        }
        catch{}
        Add("Flutter",flutter,flutterVersion,"Use the selected Flutter SDK.","Cached SDK metadata. No upgrade or downloads.");
        var dart=Find("Dart","dart.bat",Discovery.OnPath("dart.exe").FirstOrDefault());
        bool paired=dart!=null && flutter!=null && Discovery.Paths.Equals(Path.GetDirectoryName(dart),Path.GetDirectoryName(flutter));
        Add("Dart",dart,paired?dartVersion:Product(dart),"Use the selected Dart SDK.",paired?"Flutter SDK metadata.":"Executable metadata.");
        Listed("Gradle","gradle.bat","Prefer the project's Gradle wrapper.");
        Listed("Rust","rustc.exe","Activate the selected toolchain.");
        Listed("Cargo","cargo.exe","Use the matching Rust toolchain.");
        var rust=Hint("rustc")?.Path;
        string? proxy=null;
        if(rust!=null && rust.Contains(@"\rustup\toolchains\",StringComparison.OrdinalIgnoreCase))
            proxy=Path.Combine(rust[..rust.IndexOf(@"\rustup\toolchains\",StringComparison.OrdinalIgnoreCase)],"cargo","bin","rustup.exe");
        Listed("Rustup","rustup.exe","Honor project CARGO_HOME and RUSTUP_HOME.",Path.Combine(user,".cargo","bin","rustup.exe"),proxy);
        Listed("CMake","cmake.exe","Use the project SDK or developer prompt.");
        Listed("Ninja","ninja.exe","Activate the matching build environment.");
        string vswhere=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Microsoft Visual Studio","Installer","vswhere.exe");
        string? vs=(await Discovery.Query(vswhere,token,"-latest","-products","*","-requires","Microsoft.VisualStudio.Component.VC.Tools.x86.x64","-property","installationPath")).FirstOrDefault(Directory.Exists);
        string msbuild=Path.Combine(vs??"","MSBuild","Current","Bin","MSBuild.exe");
        string? ide=vs==null?null:Path.Combine(vs,"Common7","IDE","devenv.exe");
        string msvc=Path.Combine(vs??"","VC","Tools","MSVC");
        string? compiler=Directory.Exists(msvc)?Directory.EnumerateDirectories(msvc).OrderDescending().Select(d=>Path.Combine(d,"bin","Hostx64","x64","cl.exe")).FirstOrDefault(File.Exists):null;
        Add("Visual Studio",vs,Product(ide)??Product(msbuild),"Open the Visual Studio developer shell.","Selected C++ installation from vswhere.","Windows");
        Listed("MSVC","cl.exe","Activate the x64 developer prompt.",compiler);
        Listed("MSBuild","MSBuild.exe","Use a developer prompt or absolute executable.",msbuild);
        rows.AddRange(await Task.WhenAll(tasks));
        for(int i=0;i<rows.Count;i++)
        {
            var row=rows[i];
            var key=row.Name switch{
                "Rust"=>"rustc","Android CLI"=>"android","Android Emulator"=>"emulator","MSVC"=>"cl",
                "Anaconda"=>"anaconda","CUDA"=>"nvcc","NVIDIA GPU"=>"nvidia-smi",_=>InstrumentRegistry.Key(row.Name)};
            if(!universal.Entries.TryGetValue(InstrumentRegistry.Key(key),out var record) || record.Version=="" ||
               record.Status!="VERIFIED" || record.Hash=="" || row.Name is "Android SDK" or "Android NDK")continue;
            bool matches=record.Matches(record.Path);
            if(!matches && !Discovery.Paths.Equals(record.Path,row.Path))continue;
            string activation=record.Profile is "" or "direct" ? row.Activation : $"Activate {record.Profile} for {key} with the registered launcher.";
            string verified=record.Date is {} date?$" Registry verification {date.ToLocalTime():g}.":"";
            rows[i]=row with { Path=record.Path,
                State=matches?InstrumentState.AVAILABLE:InstrumentState.DEGRADED,
                Version=matches?record.Version:"Unverified",Activation=activation,
                Architecture=Architecture(record.Path),Limitation=(matches?"Executable SHA-256 matches the registry.":"Executable hash not verified. Recheck the tool.")+
                verified+(record.Architectures==""?"":" Reported architectures: "+record.Architectures)+
                (row.Name=="NVIDIA GPU"?" Version is the driver version.":"")};
        }
        return new(rows.OrderBy(r=>r.Name).ToArray(),android,universal);
    }
}
