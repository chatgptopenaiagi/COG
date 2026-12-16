using Cog;

internal static partial class Program
{
    static async Task SupplierChecks(CancellationToken cancel)
    {
        string cache=Path.Combine(Path.GetTempPath(),"COG-3-mission","qa-extras");
        var client=new PackageTransport();
        var source=new ReleaseCatalog(client);
        var release=await source.Resolve(ToolId.BuildTools,"",SourceKind.Native,false,cancel);
        var payload=release.Files.Single();
        Check(release.Format==PackageFormat.BuildTools && !release.SizeKnown && payload.Bytes>0,
            "Current Build Tools "+release.Version+" lists the bootstrapper separately from workload size");
        string path=await client.Download(ToolId.BuildTools,payload,cache,null,cancel);
        await PackageTransport.Verify(path,payload,cancel);
        VisualStudioPackages.ValidateInstaller(path,release.Version);
        Check(true,"Microsoft digest and signed Build Tools bootstrapper identity match. Installer not launched");
        var instances=await VisualStudioPackages.Instances(cancel);
        var studio=await VisualStudioPackages.Inspect(cancel);
        Check(instances.Length>0 && studio is {Working:true} && instances.Any(i=>i.Build==studio.Path) &&
            instances.All(i=>!i.Product.Contains("Ssms",StringComparison.OrdinalIgnoreCase)),
            "Existing registered Visual Studio instance supplies verified MSBuild and native tools");
        var installed=instances.First(i=>i.Build==studio!.Path);
        var inputs=new Dictionary<ToolId,ToolStatus>{{ToolId.BuildTools,studio!}};
        var plan=await new InstallPlanner(source).Plan(new([ToolId.BuildTools]),new InstallIndex(),inputs,cancel);
        Check(plan.Allowed && plan.Changes.Length==0,"A healthy native toolchain avoids new Build Tools setup");
        var add=VisualStudioPackages.Arguments(null,false);
        var change=VisualStudioPackages.Arguments(installed,false);
        Check(add.Contains("--wait") && !change.Contains("--wait") && change.Contains("modify") &&
            change.Contains(installed.Root) && add.Contains(VisualStudioPackages.Workload) &&
            change.Contains("--includeRecommended") && !add.Contains("--quiet"),"Separate, interactive supplier handoff arguments");
        var fresh=await new InstallPlanner(source).Plan(new([ToolId.BuildTools]),new InstallIndex(),new Dictionary<ToolId,ToolStatus>(),cancel);
        Check(fresh.Allowed && fresh.Changes is [{Release.Format:PackageFormat.BuildTools}] &&
            fresh.Changes.Single().Decision.Contains("Machine-wide"),"Fresh C++ plan identifies external machine-wide changes");
        string address=RustManifests.Channel+"channel-rust-stable.toml";
        string text=await client.Text(address,cancel),digest=(await client.Text(address+".sha256",cancel)).Split(' ')[0];
        string sig=await client.Text(address+".asc",cancel);
        string key=await client.Text("https://static.rust-lang.org/rust-key.gpg.ascii",cancel);
        Check(RustManifests.Authentic(text,key,sig,digest),"Live Rust publisher signature and channel checksum");
        string altered=text+" ";
        string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(altered)));
        Check(!RustManifests.Authentic(altered,key,sig,hash) && !RustManifests.Authentic(text,"",sig,digest),
            "Forged checksum with unmodified Rust signature and missing key rejected");
    }
}
