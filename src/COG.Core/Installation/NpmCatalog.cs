using System.Security.Cryptography;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cog;

public sealed partial class ReleaseCatalog
{
    const string Registry="https://registry.npmjs.org/";
    public const string Adapter="@agentclientprotocol/codex-acp", Cli="@openai/codex";
    internal const string NativeModule="node_modules/@openai/codex-win32-x64";
    static string Integrity(string value)
    {
        if(!value.StartsWith("sha512-",StringComparison.Ordinal))throw new InvalidDataException("A verified npm SHA-512 is required.");
        return PackageTransport.Digest("sha512:"+Convert.ToHexStringLower(Convert.FromBase64String(value[7..])));
    }
    static Uri NpmAddress(string url,string id)
    {
        var uri=PackageTransport.Check(new Uri(url));
        if(!url.StartsWith(Registry+id+"/-/",StringComparison.Ordinal) || uri.IdnHost!="registry.npmjs.org" ||
            !Regex.IsMatch(uri.AbsolutePath,@"^/(?:@[\w.-]+/)?[\w.-]+/-/[\w.+-]+\.tgz$") || uri.Query!="" || uri.Fragment!="")
            throw new InvalidDataException("Invalid package URL in the npm manifest.");
        return uri;
    }
    static void CheckSignature(JsonElement package,JsonElement registryKeys)
    {
        var dist=package.GetProperty("dist");
        string input=Value(package,"name")+"@"+Value(package,"version")+":"+Value(dist,"integrity");
        foreach(var key in registryKeys.GetProperty("keys").EnumerateArray())
        {
            if(Value(key,"keytype")!="ecdsa-sha2-nistp256" || Date(key,"expires")<=DateTimeOffset.UtcNow)continue;
            using var ecdsa=ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(Value(key,"key")),out _);
            foreach(var signature in dist.GetProperty("signatures").EnumerateArray())
                if(Value(signature,"keyid")==Value(key,"keyid") &&
                    ecdsa.VerifyData(Encoding.UTF8.GetBytes(input),Convert.FromBase64String(Value(signature,"sig")),
                        HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence))return;
        }
        throw new InvalidDataException("The selected npm package has no valid current registry signature.");
    }
    static string NodeRange(JsonElement package)=>package.TryGetProperty("engines",out var e)?Value(e,"node"):"";
    async Task<PackageRelease> NpmRelease(ToolId id,string requested,bool preview,CancellationToken cancel)
    {
        string name=id switch {ToolId.Acp=>Adapter,ToolId.Codex=>Cli,_=>"npm"};
        string address=Registry+name.Replace("/","%2f")+"/";
        var root=await transport.Json(address+(requested==""?"latest":requested),cancel);
        string version=Tools.Version(Value(root,"version"),preview && requested!="");
        if(Value(root,"name")!=name || requested!="" && requested!=version)throw new InvalidDataException("Unexpected npm publication.");
        var keys=await transport.Json(Registry+"-/npm/v1/keys",cancel);
        CheckSignature(root,keys);
        var packages=new JsonObject {[""]=new JsonObject { ["name"]="cog-private",["version"]="1.0.0",
            ["dependencies"]=new JsonObject{[name]=version}}};
        var lockFile=new JsonObject {["name"]="cog-private",["version"]="1.0.0",["lockfileVersion"]=3,["requires"]=true,["packages"]=packages};
        var ranges=new HashSet<string>();
        var files=new List<Payload>();
        void Add(string location,string module,JsonElement entry,bool signed)
        {
            if(!Regex.IsMatch(location,@"\A(?:node_modules/(?:@[a-zA-Z0-9._-]+/)?[a-zA-Z0-9._-]+/)*node_modules/(?:@[a-zA-Z0-9._-]+/)?[a-zA-Z0-9._-]+\z") ||
                location.Split('/').Any(s=>s is "." or "..") || packages.Count>256)throw new InvalidDataException("Unsupported dependency layout.");
            var dist=signed?entry.GetProperty("dist"):entry;
            string url=Value(dist,signed?"tarball":"resolved");
            string integrity=Value(dist,"integrity");
            var meta=signed ? new JsonObject() : JsonNode.Parse(entry.GetRawText())!.AsObject();
            if(signed)
            {
                foreach(string field in new[]{"name","version","dependencies","optionalDependencies","engines","bin","os","cpu"})
                    if(entry.TryGetProperty(field,out var value))meta[field]=JsonNode.Parse(value.GetRawText());
                meta["resolved"]=url;meta["integrity"]=integrity;
            }
            packages.Add(location,meta);
            string engine=NodeRange(entry);
            if(engine!="")ranges.Add(engine);
            string proof=signed?"npm registry signature + SHA-512":"Tagged release lock SHA-512";
            files.Add(new(module+" "+Value(entry,"version"),NpmAddress(url,module),Integrity(integrity),null,proof,location,Size(dist,"unpackedSize")));
        }
        Add("node_modules/"+name,name,root,true);
        string? codexRange=null,supplied=null;
        if(id==ToolId.Acp)
        {
            string tag="v"+version;
            var upstream=await transport.Json($"https://raw.githubusercontent.com/agentclientprotocol/codex-acp/{tag}/package-lock.json",cancel);
            if(Value(upstream,"name")!=name || Value(upstream,"version")!=version || upstream.GetProperty("lockfileVersion").GetInt32()!=3)
                throw new InvalidDataException("No matching supported ACP production lock. Choose a verified release.");
            var locked=upstream.GetProperty("packages");
            var dependencies=root.GetProperty("dependencies");
            if(!JsonElement.DeepEquals(dependencies,locked.GetProperty("").GetProperty("dependencies")))
                throw new InvalidDataException("Published adapter dependencies differ from its tagged release.");
            codexRange=Value(dependencies,Cli);
            foreach(var property in locked.EnumerateObject())
            {
                var item=property.Value;
                string path=property.Name;
                if(path=="" || item.TryGetProperty("dev",out var dev) && dev.GetBoolean())continue;
                if(item.TryGetProperty("link",out _) || item.TryGetProperty("hasInstallScript",out var hook) && hook.GetBoolean())
                    throw new InvalidDataException("This release requires an unsupported npm link or install script.");
                string module=Value(item,"name");
                if(module=="")module=path[(path.LastIndexOf("node_modules/",StringComparison.Ordinal)+13)..];
                if(item.TryGetProperty("os",out var os) && !os.EnumerateArray().Any(v=>v.GetString()=="win32") ||
                   item.TryGetProperty("cpu",out var cpu) && !cpu.EnumerateArray().Any(v=>v.GetString()=="x64"))
                {
                    if(!item.GetProperty("optional").GetBoolean() || !path.StartsWith("node_modules/@openai/codex-",StringComparison.Ordinal))
                        throw new InvalidDataException("Incompatible npm dependency platform.");
                    // Keep the upstream lock entries for npm's platform filter, without downloading them.
                    NpmAddress(Value(item,"resolved"),Cli);
                    packages.Add(path,JsonNode.Parse(item.GetRawText()));
                    continue;
                }
                if(path=="node_modules/"+Cli)supplied=Value(item,"version");
                Add(path,module,item,false);
            }
            if(string.IsNullOrEmpty(supplied) || !Tools.Satisfies(supplied,codexRange) || !packages.ContainsKey(NativeModule))
                throw new InvalidDataException("The adapter does not provide a compatible Windows Codex dependency.");
        }
        if(id is ToolId.Codex or ToolId.Acp)
        {
            string expected=(supplied??version)+"-win32-x64";
            var native=await transport.Json(Registry+"@openai%2fcodex/"+expected,cancel);
            if(Value(native,"name")!=Cli || Value(native,"version")!=expected)throw new InvalidDataException("Unexpected npm runtime package.");
            CheckSignature(native,keys);
            if(id==ToolId.Codex)
            {
                var optional=root.GetProperty("optionalDependencies");
                if(Value(optional,Cli+"-win32-x64")!="npm:"+Cli+"@"+expected)
                    throw new InvalidDataException("Unsupported Codex npm launcher layout.");
                Add(NativeModule,Cli,native,true);
                packages[NativeModule]!["optional"]=true;
                // npm ci checks the complete lock, even on a single target. Supply
                // metadata for the publisher's other platforms, never their payloads.
                foreach(var alias in optional.EnumerateObject())
                {
                    if("node_modules/"+alias.Name==NativeModule)continue;
                    string pattern="npm:"+Cli+"@"+version+"-";
                    string value=alias.Value.GetString()??"";
                    if(!value.StartsWith(pattern,StringComparison.Ordinal) ||
                        !Regex.IsMatch(value[pattern.Length..],@"^[a-z0-9]+-[a-z0-9]+$") ||
                        alias.Name!=Cli+"-"+value[pattern.Length..])
                        throw new InvalidDataException("Unrecognized optional runtime in the npm package.");
                    string platformVersion=value[("npm:"+Cli+"@").Length..];
                    var other=await transport.Json(address+platformVersion,cancel);
                    CheckSignature(other,keys);
                    if(Value(other,"name")!=Cli || Value(other,"version")!=platformVersion ||
                        other.GetProperty("os").EnumerateArray().Any(v=>v.GetString()=="win32") &&
                        other.GetProperty("cpu").EnumerateArray().Any(v=>v.GetString()=="x64"))
                        throw new InvalidDataException("Ambiguous npm platform metadata.");
                    string location="node_modules/"+alias.Name;
                    Add(location,Cli,other,true);
                    packages[location]!["optional"]=true;
                    files.RemoveAt(files.Count-1);
                }
            }
            else
            {
                int index=files.FindIndex(f=>f.NpmLocation==NativeModule);
                var dist=native.GetProperty("dist");
                if(files[index].Digest!=Integrity(Value(dist,"integrity")))throw new InvalidDataException("The adapter lock and official runtime digest disagree.");
                files[index]=files[index] with { Unpacked=Size(dist,"unpackedSize"),Proof="npm registry signature + tagged lock SHA-512" };
            }
        }
        var lengths=new long?[files.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0,files.Count),new ParallelOptions{MaxDegreeOfParallelism=6,CancellationToken=cancel},
            async (index,ct)=>lengths[index]=await transport.Length(files[index].Url,ct));
        var payloads=files.Select((f,i)=>f with {Bytes=lengths[i]}).ToArray();
        string repo=id switch { ToolId.Acp=>"agentclientprotocol/codex-acp",ToolId.Codex=>"openai/codex",_=>"npm/cli" };
        string releaseTag=(id==ToolId.Codex?"rust-v":"v")+version;
        DateTimeOffset? published=null;
        try{published=Date(await transport.Json(GitHub+repo+"/releases/tags/"+releaseTag,cancel),"published_at");}
        catch(Exception ex) when(ex is HttpRequestException or TimeoutException or JsonException){}
        return new(id,version,"npm registry",name,id==ToolId.Npm ? PackageFormat.TarGz:PackageFormat.NpmTree,
            payloads,"https://github.com/"+repo+"/releases/tag/"+releaseTag,published,[..ranges],codexRange,supplied,lockFile.ToJsonString());
    }
}
