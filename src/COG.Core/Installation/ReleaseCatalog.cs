using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cog;

public sealed partial class ReleaseCatalog(PackageTransport transport) : IReleaseSource
{
    const string GitHub="https://api.github.com/repos/";
    const string OpenAI="https://releases.openai.com/codex/";
    const string Node="https://nodejs.org/dist/";
    readonly Dictionary<ToolId,(string Repo,string Pattern,string Tag)> github=new()
    {
        [ToolId.PowerShell]=("PowerShell/PowerShell",@"^PowerShell-[\w.+-]+-win-x64\.zip$","v"),
        [ToolId.GitHub]=("cli/cli",@"^gh_[\w.+-]+_windows_amd64\.zip$","v"),
        [ToolId.Git]=("git-for-windows/git",@"^MinGit-[0-9.]+-64-bit\.zip$","v"),
        [ToolId.CMake]=("Kitware/CMake",@"^cmake-[\w.+-]+-windows-x86_64\.zip$","v"),
        [ToolId.Ninja]=("ninja-build/ninja",@"^ninja-win\.zip$","v"),
        [ToolId.Kotlin]=("JetBrains/kotlin",@"^kotlin-compiler-[\d.]+\.zip$","v"),
        [ToolId.Cog]=("chatgptopenaiagi/COG",@"^COG-Setup-[0-9.]+-win-x64\.exe$","v")
    };
    public async Task<PackageRelease> Resolve(ToolId id,string version,SourceKind source,bool preview,CancellationToken cancel)
    {
        if(Tools.Platform!="x64")throw new PlatformNotSupportedException("The private package catalog has been verified only for Windows x64.");
        if(version.Length>0 && !(id==ToolId.Java && source==SourceKind.Native && version==JdkLine(version)))Tools.Version(version,preview);
        if(id==ToolId.BuildTools)return await BuildTools(version,cancel);
        if(source==SourceKind.WinGet || id is
            ToolId.Llvm or ToolId.Ollama)
            return await WindowsPackages.Resolve(id,version,cancel);
        return id switch
        {
            ToolId.Codex when source!=SourceKind.Npm => await NativeCodex(version,preview,cancel),
            ToolId.Codex or ToolId.Acp or ToolId.Npm => await NpmRelease(id,version,preview,cancel),
            ToolId.Node=>await NodeRelease(version,preview,cancel),
            ToolId.Gradle=>await Gradle(version,cancel),
            ToolId.Flutter=>await Flutter(version,preview,cancel),
            ToolId.Android=>await AndroidCli(version,cancel),
            ToolId.Dart=>await Dart(version,cancel),
            ToolId.Rust or ToolId.Cargo=>await Rust(version,cancel),
            ToolId.Python=>await Python(version,cancel),
            ToolId.DotNet=>await DotNet(version,cancel),
            ToolId.Go=>await Go(version,cancel),
            ToolId.Sqlite=>await SQLite(version,cancel),
            _=>await GithubRelease(id,version,preview,cancel)
        };
    }
    static string Value(JsonElement obj,string key) =>
        obj.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.String ? v.GetString()!:"";
    static DateTimeOffset? Date(JsonElement obj,string key) =>
        DateTimeOffset.TryParse(Value(obj,key),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var stamp)?stamp:null;
    static long? Size(JsonElement obj,string key)=>obj.TryGetProperty(key,out var v) && v.TryGetInt64(out long n) && n>0?n:null;

    async Task<PackageRelease> NativeCodex(string requested,bool preview,CancellationToken cancel)
    {
        const string asset="codex-package-x86_64-pc-windows-msvc.tar.gz";
        JsonElement release;
        try
        {
            release=await transport.Json(OpenAI+(requested==""?"channels/latest":"releases/"+requested+"/release.json"),cancel);
        }
        catch(Exception ex) when(ex is HttpRequestException or TimeoutException)
        {
            release=await transport.Json(GitHub+"openai/codex/releases/"+(requested==""?"latest":"tags/rust-v"+requested),cancel);
        }
        string tag=Value(release,"tag_name");
        if(!tag.StartsWith("rust-v",StringComparison.Ordinal))throw new InvalidDataException("Unexpected Codex release tag.");
        string version=Tools.Version(tag[6..],preview && requested!="");
        if(requested!="" && requested!=version)throw new InvalidDataException("The release tag does not match your selection.");
        var metadata=release.GetProperty("assets").EnumerateArray().SingleOrDefault(a=>Value(a,"name")==asset);
        if(metadata.ValueKind!=JsonValueKind.Object)
            throw new InvalidDataException("No supported Windows package was published for this release. Choose npm or another version.");
        string url=Value(metadata,"browser_download_url");
        string gh="https://github.com/openai/codex/releases/download/"+tag+"/";
        if(url!=OpenAI+"releases/"+version+"/"+asset && url!=gh+asset)throw new InvalidDataException("Unexpected Codex package origin.");
        var uri=new Uri(url);
        string digest=PackageTransport.Digest(Value(metadata,"digest"));
        var length=Size(metadata,"size")??await transport.Length(uri,cancel);
        DateTimeOffset? date=Date(release,"published_at");
        if(!date.HasValue)
        {
            try
            {
                var other=await transport.Json(GitHub+"openai/codex/releases/tags/"+tag,cancel);
                var match=other.GetProperty("assets").EnumerateArray().FirstOrDefault(a=>Value(a,"name")==asset);
                if(match.ValueKind==JsonValueKind.Object && Value(match,"digest").Length>0 && Value(match,"digest")!=digest)
                    throw new InvalidDataException("The publisher manifests disagree. No package was installed.");
                date=Date(other,"published_at");
            }
            catch(Exception e) when(e is HttpRequestException or TimeoutException or JsonException){}
        }
        return new(ToolId.Codex,version,"OpenAI releases",asset,PackageFormat.TarGz,
            [new(asset,uri,digest,length,"OpenAI release SHA-256")],
            "https://github.com/openai/codex/releases/tag/"+tag,date);
    }
    async Task<PackageRelease> NodeRelease(string requested,bool preview,CancellationToken cancel)
    {
        var index=await transport.Json(Node+"index.json",cancel);
        var item=index.EnumerateArray().FirstOrDefault(r=>r.GetProperty("files").EnumerateArray().Any(f=>f.GetString()=="win-x64-zip") &&
            (requested.Length==0?Value(r,"lts").Length>0:Value(r,"version")=="v"+requested));
        if(item.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("No matching official Windows Node.js ZIP was found.");
        string version=Tools.Version(Value(item,"version").TrimStart('v'),preview);
        string folder=Node+"v"+version+"/";
        string name="node-v"+version+"-win-x64.zip";
        var checks=await transport.Text(folder+"SHASUMS256.txt",cancel,1_000_000);
        var hash=Regex.Match(checks,@"(?m)^([a-fA-F0-9]{64})\s+\*?"+Regex.Escape(name)+@"\s*$");
        var url=new Uri(folder+name);
        var file=new Payload(name,url,PackageTransport.Digest("sha256:"+hash.Groups[1].Value),
            await transport.Length(url,cancel),"Node.js SHASUMS256 + Windows Authenticode");
        return new(ToolId.Node,version,"Node.js Windows ZIP",name,PackageFormat.Zip,[file],
            "https://nodejs.org/en/blog/release/v"+version,Date(item,"date"),BundledNpm:Value(item,"npm"));
    }
    // Keep major Java lines independent. A project can ask for the current
    // patch of an LTS line, or the user can request a complete release tag.
    public static string JdkLine(string? version)=>version?.Split('.',2)[0] switch
    {
        "17"=>"17","21"=>"21","25"=>"25",_=>""
    };
    async Task<PackageRelease> GithubRelease(ToolId id,string requested,bool preview,CancellationToken cancel)
    {
        (string Repo,string Pattern,string Tag) spec;
        if(id==ToolId.Java)
        {
            string line=requested.Length==0?"21":JdkLine(requested);
            if(line=="")throw new NotSupportedException("Choose a Temurin JDK 17, 21 or 25 release, or select an installed Java.");
            if(requested==line)requested="";
            spec=("adoptium/temurin"+line+"-binaries",@"^OpenJDK"+line+@"U-jdk_x64_windows_hotspot_[\w.+-]+\.zip$","jdk-");
        }
        else if(!github.TryGetValue(id,out spec))throw new NotSupportedException("The selected component has no independent distribution.");
        string tag=spec.Tag+requested;
        if(id==ToolId.Git && requested.Length>0)
        {
            string[] parts=requested.Split('.');
            tag="v"+string.Join('.',parts.Take(3))+".windows."+(parts.ElementAtOrDefault(3)??"1");
        }
        string selector=requested==""?"latest":"tags/"+Uri.EscapeDataString(tag);
        var release=await transport.Json(GitHub+spec.Repo+"/releases/"+selector,cancel);
        if(release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() && (!preview || requested==""))
            throw new InvalidDataException("A published stable package is required.");
        string publishedTag=Value(release,"tag_name");
        if(!publishedTag.StartsWith(spec.Tag,StringComparison.Ordinal) || requested!="" && tag!=publishedTag)
            throw new InvalidDataException("The publisher returned an unexpected release.");
        string version=Tools.Version(publishedTag[spec.Tag.Length..].Replace(".windows.","."),preview);
        var item=release.GetProperty("assets").EnumerateArray().SingleOrDefault(a=>Regex.IsMatch(Value(a,"name"),spec.Pattern));
        if(item.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("No supported Windows asset in the publisher's release.");
        string name=Value(item,"name");
        if(id==ToolId.Cog && name!="COG-Setup-"+version+"-win-x64.exe")
            throw new InvalidDataException("The COG installer filename does not match the release tag.");
        var uri=PackageTransport.Check(new Uri(Value(item,"browser_download_url")));
        if(Uri.UnescapeDataString(uri.AbsoluteUri)!=$"https://github.com/{spec.Repo}/releases/download/{publishedTag}/{name}")
            throw new InvalidDataException("Unexpected release destination.");
        var file=new Payload(name,uri,PackageTransport.Digest(Value(item,"digest")),Size(item,"size"),"GitHub release asset SHA-256");
        return new(id,version,"GitHub releases",spec.Repo,id==ToolId.Cog?PackageFormat.Setup:PackageFormat.Zip,[file],
            $"https://github.com/{spec.Repo}/releases/tag/{publishedTag}",Date(release,"published_at"));
    }
    async Task<PackageRelease> Gradle(string requested,CancellationToken cancel)
    {
        var item=await transport.Json("https://services.gradle.org/versions/current",cancel);
        string version=requested==""?Tools.Version(Value(item,"version")):Tools.Version(requested);
        string name="gradle-"+version+"-bin.zip";
        var url=new Uri("https://services.gradle.org/distributions/"+name);
        string hash=version==Value(item,"version")?Value(item,"checksum"):(await transport.Text(url+".sha256",cancel,2048)).Trim();
        var file=new Payload(name,url,PackageTransport.Digest("sha256:"+hash),await transport.Length(url,cancel),"Gradle release SHA-256");
        return new(ToolId.Gradle,version,"Gradle distributions",name,PackageFormat.Zip,[file],"https://docs.gradle.org/"+version+"/release-notes.html");
    }
    async Task<PackageRelease> Flutter(string requested,bool preview,CancellationToken cancel)
    {
        const string feed="https://storage.googleapis.com/flutter_infra_release/releases/";
        var json=await transport.Json(feed+"releases_windows.json",cancel);
        var item=json.GetProperty("releases").EnumerateArray().FirstOrDefault(r=>(Value(r,"dart_sdk_arch") is "x64" or "") &&
            (requested.Length==0 ? Value(r,"hash")==Value(json.GetProperty("current_release"),"stable") :
            Value(r,"version")==requested && (preview || Value(r,"channel")=="stable")));
        if(item.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("A compatible Flutter release was not found.");
        var version=Tools.Version(Value(item,"version"),preview);
        string name=Value(item,"archive");
        if(!Regex.IsMatch(name,@"^(stable|beta)/windows/flutter_windows_[\w.+-]+\.zip$"))throw new InvalidDataException("Unsupported Flutter archive.");
        var uri=new Uri(feed+name);
        var file=new Payload(Path.GetFileName(name),uri,PackageTransport.Digest("sha256:"+Value(item,"sha256")),await transport.Length(uri,cancel),"Flutter release SHA-256");
        return new(ToolId.Flutter,version,"Flutter SDK",name,PackageFormat.Zip,[file],"https://docs.flutter.dev/release/release-notes",
            Date(item,"release_date"),BundledDart:Value(item,"dart_sdk_version"));
    }
}
