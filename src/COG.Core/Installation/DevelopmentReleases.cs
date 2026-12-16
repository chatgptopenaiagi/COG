using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cog;

public sealed partial class ReleaseCatalog
{
    public async Task<PackageRelease> ResolveRequirement(ToolId id,string version,SourceKind source,bool preview,
        string? constraint,CancellationToken cancel)
    {
        if(id==ToolId.DotNet && source==SourceKind.Native && version=="" && constraint is {Length:>0} &&
            Regex.Match(constraint,@"^>=(\d+\.\d+\.\d+)(?:\s+<\d+\.\d+\.\d+)?$") is {Success:true} range)
        {
            if(Tools.Platform!="x64")throw new PlatformNotSupportedException("The private SDK package is available only for Windows x64.");
            // global.json roll-forward often constrains the feature band.
            // Respect that band even when a newer SDK exists on the same line.
            return await DotNet(FeatureLine(range.Groups[1].Value),cancel,constraint);
        }
        return await Resolve(id,version,source,preview,cancel);
    }
    // All four feeds expose a digest for the exact archive. Check the expected
    // architecture, artifact name and host as well as that upstream value.
    public static string FeatureLine(string? version)=>version is null?"":Regex.Match(version,@"^\d{1,4}\.\d{1,5}(?=\.|$)").Value;
    public static bool IsSeries(ToolId id,string version)=>version.Length>0 && id switch
    {
        ToolId.Java=>version==JdkLine(version),
        ToolId.Python or ToolId.DotNet or ToolId.Go=>version==FeatureLine(version),_=>false
    };
    public static string UpdateLine(ToolId id,string version)=>id switch
    {
        ToolId.Java=>JdkLine(version),
        ToolId.Python or ToolId.DotNet=>FeatureLine(version),
        _=>""
    };
    static bool SelectVersion(ToolId id,string requested,string value)=>
        Regex.IsMatch(value,@"^\d{1,4}\.\d{1,5}(?:\.\d{1,6})?$") &&
        (requested=="" || value==requested || IsSeries(id,requested) && value.StartsWith(requested+".",StringComparison.Ordinal));

    async Task<PackageRelease> Python(string requested,CancellationToken cancel)
    {
        const string prefix="https://www.python.org/ftp/python/";
        string page="index-windows.json";
        for(int i=0;i<3;i++)
        {
            var json=await transport.Json(prefix+page,cancel);
            var items=json.GetProperty("versions").EnumerateArray()
                .Where(e=>Value(e,"company")=="PythonCore" && Value(e,"executable")==@".\python.exe" &&
                    SelectVersion(ToolId.Python,requested,Value(e,"sort-version")) &&
                    Value(e,"id")=="pythoncore-"+FeatureLine(Value(e,"sort-version"))+"-64")
                .OrderByDescending(e=>Discovery.ParseVersion(Value(e,"sort-version")));
            var row=items.FirstOrDefault();
            if(row.ValueKind==JsonValueKind.Object)
            {
                string version=Tools.Version(Value(row,"sort-version"));
                string name="python-"+version+"-amd64.zip";
                string address=prefix+version+"/"+name;
                if(row.GetProperty("schema").GetInt32()!=1 || Value(row,"url")!=address)
                    throw new InvalidDataException("The selected CPython distribution changed. Review the Windows release.");
                var uri=new Uri(address);
                var hash=PackageTransport.Digest("sha256:"+Value(row.GetProperty("hash"),"sha256"));
                var file=new Payload(name,uri,hash,await transport.Length(uri,cancel),"Python Windows index SHA-256");
                return new(ToolId.Python,version,"Python Software Foundation",Value(row,"id"),PackageFormat.Zip,[file],
                    "https://www.python.org/downloads/release/python-"+version.Replace(".","")+"/");
            }
            page=Value(json,"next");
            if(!Regex.IsMatch(page,@"^index-windows-[a-z0-9-]+\.json$"))break;
        }
        throw new InvalidDataException("No matching standard CPython x64 ZIP in the Windows index. Choose another available version.");
    }

    async Task<PackageRelease> Go(string requested,CancellationToken cancel)
    {
        var items=await transport.Json("https://go.dev/dl/?mode=json"+(requested==""?"":"&include=all"),cancel);
        foreach(var row in items.EnumerateArray())
        {
            string tag=Value(row,"version");
            if(!row.GetProperty("stable").GetBoolean() || !tag.StartsWith("go") || !SelectVersion(ToolId.Go,requested,tag[2..]))continue;
            string name=tag+".windows-amd64.zip";
            var asset=row.GetProperty("files").EnumerateArray().SingleOrDefault(e=>Value(e,"filename")==name &&
                Value(e,"os")=="windows" && Value(e,"arch")=="amd64" && Value(e,"kind")=="archive" && Value(e,"version")==tag);
            if(asset.ValueKind!=JsonValueKind.Object)continue;
            var file=new Payload(name,new("https://go.dev/dl/"+name),PackageTransport.Digest("sha256:"+Value(asset,"sha256")),
                Size(asset,"size"),"Go distribution SHA-256");
            return new(ToolId.Go,Tools.Version(tag[2..]),"Go releases",name,PackageFormat.Zip,[file],
                "https://go.dev/doc/devel/release#"+FeatureLine(tag[2..])+".minor");
        }
        throw new InvalidDataException("No matching stable Go Windows x64 archive was found.");
    }

    async Task<PackageRelease> SQLite(string requested,CancellationToken cancel)
    {
        if(!SHA3_256.IsSupported)throw new NotSupportedException("This Windows version lacks SHA3-256. Select WinGet for SQLite.");
        const string prefix="https://www.sqlite.org/";
        var text=await transport.Text(prefix+"download.html",cancel,1_000_000);
        // SQLite publishes a CSV product table for automated download tools.
        var row=Regex.Match(text,@"(?m)^PRODUCT,(\d+\.\d+\.\d+(?:\.\d+)?),(\d{4}/sqlite-tools-win-x64-\d+\.zip),(\d+),([a-fA-F0-9]{64})\r?$");
        if(!row.Success || requested!="" && requested!=row.Groups[1].Value)
            throw new InvalidDataException("The current SQLite tools archive could not be matched. Choose the current release.");
        string version=Tools.Version(row.Groups[1].Value);
        var uri=new Uri(prefix+row.Groups[2].Value);
        var file=new Payload(Path.GetFileName(uri.LocalPath),uri,PackageTransport.Digest("sha3-256:"+row.Groups[4].Value),
            long.Parse(row.Groups[3].Value),"SQLite published SHA3-256");
        return new(ToolId.Sqlite,version,"SQLite",file.Name,PackageFormat.Zip,[file],prefix+"changes.html");
    }

    async Task<PackageRelease> DotNet(string requested,CancellationToken cancel,string? constraint=null)
    {
        const string prefix="https://builds.dotnet.microsoft.com/dotnet/";
        const string feeds=prefix+"release-metadata/";
        string line=FeatureLine(requested);
        var index=await transport.Json(feeds+"releases-index.json",cancel);
        var channel=index.GetProperty("releases-index").EnumerateArray().Where(e=>
            Value(e,"support-phase") is "active" or "maintenance" &&
            (line!=""?Value(e,"channel-version")==line:Value(e,"release-type")=="lts"))
            .OrderByDescending(e=>Discovery.ParseVersion(Value(e,"latest-sdk"))).FirstOrDefault();
        if(channel.ValueKind!=JsonValueKind.Object)
            throw new InvalidDataException("This .NET SDK line has no matching supported release. Choose an active SDK line.");
        line=Value(channel,"channel-version");
        if(!IsSeries(ToolId.DotNet,line) || Value(channel,"releases.json")!=feeds+line+"/releases.json")
            throw new InvalidDataException("Unexpected Microsoft .NET release channel.");
        string version=requested==""||requested==line?Tools.Version(Value(channel,"latest-sdk")):requested;
        if(FeatureLine(version)!=line)throw new InvalidDataException("The selected SDK does not match the release channel.");
        var catalog=await transport.Json(feeds+line+"/releases.json",cancel);
        if(constraint!=null)
        {
            version=catalog.GetProperty("releases").EnumerateArray()
                .Where(r=>r.TryGetProperty("sdks",out var builds) && builds.ValueKind==JsonValueKind.Array)
                .SelectMany(r=>r.GetProperty("sdks").EnumerateArray()).Select(s=>Value(s,"version"))
                .Where(v=>SelectVersion(ToolId.DotNet,line,v) && DevelopmentRegistry.VersionMatches(v,constraint))
                .OrderByDescending(Discovery.ParseVersion).FirstOrDefault()??
                throw new InvalidDataException("The current Microsoft catalog has no stable SDK in this project's roll-forward range.");
        }
        foreach(var release in catalog.GetProperty("releases").EnumerateArray())
        {
            if(!release.TryGetProperty("sdks",out var sdks) || sdks.ValueKind!=JsonValueKind.Array)continue;
            foreach(var sdk in sdks.EnumerateArray().Where(s=>Value(s,"version")==version))
            {
                string name="dotnet-sdk-"+version+"-win-x64.zip";
                string url=prefix+"Sdk/"+version+"/"+name;
                var row=sdk.GetProperty("files").EnumerateArray().SingleOrDefault(e=>Value(e,"rid")=="win-x64" && Value(e,"url")==url);
                if(row.ValueKind!=JsonValueKind.Object)continue;
                var uri=new Uri(url);
                var file=new Payload(name,uri,PackageTransport.Digest("sha512:"+Value(row,"hash")),
                    await transport.Length(uri,cancel),"Microsoft .NET SHA-512");
                return new(ToolId.DotNet,version,"Microsoft .NET",name,PackageFormat.Zip,[file],
                    "https://dotnet.microsoft.com/download/dotnet/"+line,Date(release,"release-date"));
            }
        }
        throw new InvalidDataException("The chosen .NET SDK was not found in the Microsoft release feed.");
    }
}
