using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;

namespace Cog;

public static class RustManifests
{
    // Pin the primary Rust release signer. A key rotation needs an independent review.
    public const string Fingerprint="108F66205EAEB0AAA8DD5E1C85AB96E6FA1BE5FE";
    public const string Target="x86_64-pc-windows-msvc";
    public const string Channel="https://static.rust-lang.org/dist/";
    static readonly string[] Components=["rustc","rust-std","cargo","rustfmt-preview","clippy-preview"];
    static Stream Decode(string armored)
    {
        if(armored.Length>65536)throw new InvalidDataException("Unexpected Rust signature data.");
        return PgpUtilities.GetDecoderStream(new MemoryStream(Encoding.ASCII.GetBytes(armored)));
    }
    public static bool Authentic(string manifest,string key,string signature,string digest)
    {
        if(manifest.Length>4_194_304)return false;
        try
        {
            byte[] data=Encoding.UTF8.GetBytes(manifest);
            if(!string.Equals(Convert.ToHexString(SHA256.HashData(data)),digest,StringComparison.OrdinalIgnoreCase))return false;
            using var keys=Decode(key);
            var ring=new PgpPublicKeyRing(keys);
            var signer=ring.GetPublicKey();
            if(!signer.IsMasterKey || Convert.ToHexString(signer.GetFingerprint())!=Fingerprint || signer.HasRevocation())return false;
            using var bytes=Decode(signature);
            if(new PgpObjectFactory(bytes).NextPgpObject() is not PgpSignatureList {Count:1} signatures)return false;
            var sig=signatures[0];
            if(sig.KeyId!=signer.KeyId || sig.SignatureType!=PgpSignature.BinaryDocument ||
                sig.HashAlgorithm is not (HashAlgorithmTag.Sha256 or HashAlgorithmTag.Sha384 or HashAlgorithmTag.Sha512))return false;
            sig.InitVerify(signer);
            sig.Update(data);
            return sig.Verify();
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){return false;}
    }

    // Only the signed manifest v2 subset used for stable Windows components.
    internal static (string Version,string Date,Payload[] Packages) Parse(string text)
    {
        var fields=new Dictionary<(string Section,string Key),string>();
        string section="";
        using var reader=new StringReader(text);
        while(reader.ReadLine() is {} row)
        {
            if(row.StartsWith('[')){section=row;continue;}
            if(section!="" && section!="[pkg.rustc]" && !section.EndsWith("."+Target+"]",StringComparison.Ordinal))continue;
            int split=row.IndexOf(" = ",StringComparison.Ordinal);
            if(split<1)continue;
            string name=row[..split];
            if(name is not ("manifest-version" or "date" or "version" or "available" or "url" or "hash"))continue;
            if(!fields.TryAdd((section,name),row[(split+3)..].Trim('"')))throw new InvalidDataException("Repeated Rust manifest field.");
        }
        string Field(string group,string name)=>fields.GetValueOrDefault((group,name))??throw new InvalidDataException("Missing Rust component metadata.");
        string date=Field("","date");
        if(Field("","manifest-version")!="2" || !DateOnly.TryParseExact(date,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _))
            throw new InvalidDataException("Unsupported Rust release manifest.");
        string version=Tools.Version(Field("[pkg.rustc]","version").Split(' ')[0]);
        var files=new List<Payload>();
        foreach(string part in Components)
        {
            string key="[pkg."+part+".target."+Target+"]";
            string file=part.Replace("-preview","")+"-"+version+"-"+Target+".tar.gz";
            string url=Channel+date+"/"+file;
            if(Field(key,"available")!="true" || Field(key,"url")!=url)
                throw new InvalidDataException("Rust does not publish this component for Windows x64.");
            files.Add(new(file,new Uri(url),PackageTransport.Digest("sha256:"+Field(key,"hash")),null,
                "Rust OpenPGP-signed manifest and component SHA-256"));
        }
        return (version,date,[..files]);
    }
    internal static async Task Stage(string stage,PackageRelease release,string[] archives,CancellationToken cancel)
    {
        if(archives.Length!=Components.Length || Directory.Exists(stage) || File.Exists(stage))
            throw new InvalidDataException("Unexpected Rust staging state.");
        InstallFiles.DirectorySafe(stage);
        for(int i=0;i<archives.Length;i++)
        {
            string key=Components[i],slug=key.Replace("-preview","");
            string name=slug+"-"+release.Version+"-"+Target;
            if(release.Files[i].Name!=name+".tar.gz")throw new InvalidDataException("Unexpected Rust component.");
            string extraction=InstallFiles.Child(stage,Guid.NewGuid().ToString("N"));
            await InstallFiles.Extract(archives[i],extraction,PackageFormat.TarGz,cancel,2_147_483_648);
            string top=InstallFiles.Child(extraction,name);
            string part=key=="rust-std"?key+"-"+Target:key;
            string folder=InstallFiles.Child(top,part);
            if(!File.Exists(Path.Combine(folder,"manifest.in")) || !File.Exists(Path.Combine(top,"components")) ||
                (await File.ReadAllTextAsync(Path.Combine(top,"components"),cancel)).Trim()!=part)
                throw new InvalidDataException("The Rust component layout changed. Use the original installer.");
            // Copy the verified payload only. No shell installer, user PATH edits or Rustup state.
            foreach(string path in InstallFiles.Contents(folder))
            {
                cancel.ThrowIfCancellationRequested();
                string rel=Path.GetRelativePath(folder,path);
                if(rel=="manifest.in")continue;
                string output=InstallFiles.Child(stage,rel);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                if(File.Exists(output))
                {
                    if(await InstallFiles.Hash(output,cancel)!=await InstallFiles.Hash(path,cancel))
                        throw new InvalidDataException("Two Rust components supplied conflicting files.");
                    continue;
                }
                File.Copy(path,output,false);
            }
            InstallFiles.DeleteOwned(stage,extraction);
        }
    }
}

public sealed partial class ReleaseCatalog
{
    async Task<PackageRelease> Rust(string requested,CancellationToken cancel)
    {
        string address=RustManifests.Channel+"channel-rust-"+(requested==""?"stable":Tools.Version(requested))+".toml";
        string text=await transport.Text(address,cancel,4_194_304);
        string digest=(await transport.Text(address+".sha256",cancel,1024)).Split(' ')[0];
        string signature=await transport.Text(address+".asc",cancel,65536);
        string key=await transport.Text("https://static.rust-lang.org/rust-key.gpg.ascii",cancel,65536);
        if(!RustManifests.Authentic(text,key,signature,digest))
            throw new InvalidDataException("The Rust release signature or channel checksum could not be verified. No package was launched.");
        var manifest=RustManifests.Parse(text);
        if(requested!="" && manifest.Version!=requested)throw new InvalidDataException("Wrong Rust channel version.");
        var packages=await Task.WhenAll(manifest.Packages.Select(async file=>file with {Bytes=await transport.Length(file.Url,cancel)}));
        return new(ToolId.Rust,manifest.Version,"Rust project • signed stable channel","rust-"+RustManifests.Target,
            PackageFormat.RustComponents,packages,"https://github.com/rust-lang/rust/releases/tag/"+manifest.Version,
            DateTimeOffset.Parse(manifest.Date+"T00:00:00Z",CultureInfo.InvariantCulture));
    }
}
