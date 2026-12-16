using Cog;
using System.Text.Json;

internal static partial class Program
{
    static int checks;
    static readonly List<string> Passed=[];
    static void Check(bool success,string message)
    {
        if(!success)throw new InvalidOperationException(message);
        Passed.Add(message);
        Console.WriteLine("PASS "+(++checks)+" "+message);
    }
    static async Task Main(string[] args)
    {
        string profile=Path.Combine(Path.GetTempPath(),"COG QA ! & (München) 日本語",Guid.NewGuid().ToString("N"));
        LocalData.SelectProfile(profile);
        LocalData.SecureDirectory(profile);
        string cache=Path.Combine(Path.GetTempPath(),"COG-3-mission","qa-downloads");
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(45));
        CancellationToken token=limit.Token;
        if(args.Contains("--isolated"))await Isolated(profile,token);
        if(args.Contains("--setup"))await InstallerIdentity(args[Array.IndexOf(args,"--setup")+1],token);
        if(args.Contains("--development"))await DevelopmentFixtures(profile,token);
        if(args.Contains("--workstation") || args.Contains("--lab"))
            await Workstation(profile,args,token);
        if(args.Contains("--catalog"))await Catalog(cache,args.Contains("--download"),token);
        if(args.Contains("--suppliers"))await SupplierChecks(token);
        if(args.Contains("--languages"))await LanguageArchives(args.Contains("--download"),token);
        if(args.Contains("--packages"))await RealInstallation(cache,args.Contains("--verify-removal"),token);
        if(args.Contains("--optional"))await OptionalInstallation(args,token);
        if(args.Contains("--evidence"))
        {
            string path=args[Array.IndexOf(args,"--evidence")+1];
            File.WriteAllText(path,JsonSerializer.Serialize(new{utc=DateTimeOffset.UtcNow,checks,passed=Passed},new JsonSerializerOptions{WriteIndented=true}));
        }
        Console.WriteLine($"{checks} installation checks passed.");
    }
    // Test only the receipts produced by this run, using the product's normal
    // ownership, integrity, dependency, open-process and recovery checks.
    static async Task VerifyRemoval(InstallStore store,InstallEngine engine,string location,CancellationToken cancel)
    {
        string prefix=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()))+"\\";
        var index=store.Load();
        if(!LocalData.Root.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) || store.Root!=LocalData.Root ||
            !location.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) || index.Location!=location ||
            index.Versions.Count==0 || index.Versions.Any(r=>r.Directory!=InstallStore.VersionPath(location,r.Id,r.Key)))
            throw new InvalidOperationException("The private QA installation location changed.");
        var supported=index.Versions.Select(r=>r.Id).Distinct().ToHashSet();
        var order=InstallPlanner.Order(supported,id=>index.Versions.Where(r=>r.Id==id)
            .SelectMany(r=>r.Dependencies).Where(supported.Contains).Distinct().ToArray());
        var receipts=order.Reverse().SelectMany(id=>index.Versions.Where(r=>r.Id==id)).ToArray();
        if(supported.Contains(ToolId.Flutter) && index.Selected(ToolId.Git) is {} git)
            await MustFail<InvalidOperationException>(()=>engine.Remove(git.Key,cancel),
                "The installer preserves Git while the private Flutter release depends on it","referenced by a dependency");
        foreach(var receipt in receipts)
        {
            if(InstallFiles.Contents(receipt.Directory).Any(p=>Path.GetExtension(p).ToLowerInvariant() is ".sqlite" or ".sqlite3" or ".db"))
                throw new InvalidOperationException("An unexpected database was found in the test package.");
            await engine.Remove(receipt.Key,cancel);
            Check(!Directory.Exists(receipt.Directory),"Removed the verified private "+receipt.Id+" "+receipt.Version+" test installation");
        }
        Check(store.Load().Versions.Count==0 && store.Pending()==null && store.History().Any(h=>h.Action==PlanAction.Remove),
            "Private uninstall leaves the operation history with no active versions or interrupted transactions");
    }
    static async Task InstallerIdentity(string path,CancellationToken cancel)
    {
        var file=new FileInfo(path);
        var package=new Payload(file.Name,new Uri("https://github.com/chatgptopenaiagi/COG/releases/download/v3.0.0/"+file.Name),
            "sha256:"+await InstallFiles.Hash(file.FullName,cancel),file.Length,"Local build fingerprint");
        var release=new PackageRelease(ToolId.Cog,"3.0.0","GitHub releases","chatgptopenaiagi/COG",PackageFormat.Setup,[package],"");
        await InstallEngine.CheckInstaller(file.FullName,release,cancel);
        Check(true,"Self-update product and version match this build of COG setup");
        var other=package with{Name="COG-Setup-3.1.0-win-x64.exe"};
        await MustFail<InvalidDataException>(()=>InstallEngine.CheckInstaller(path,release with {Version="3.1.0",Files=[other]},cancel),
            "A renamed installer cannot pass as a newer version");
        await MustFail<InvalidDataException>(()=>InstallEngine.CheckInstaller(path,release with {PackageId="unrecognized"},cancel),
            "Self-update rejects an unrecognized project");
    }
    static async Task Catalog(string cache,bool download,CancellationToken cancel)
    {
        var transport=new PackageTransport();
        var catalog=new ReleaseCatalog(transport);
        foreach(var (id,source) in new[]{
            (ToolId.Codex,SourceKind.Native),(ToolId.Node,SourceKind.Native),(ToolId.Acp,SourceKind.Npm),
            (ToolId.Codex,SourceKind.Npm),(ToolId.Npm,SourceKind.Npm),(ToolId.PowerShell,SourceKind.Native),
            (ToolId.Git,SourceKind.Native),(ToolId.GitHub,SourceKind.Native),(ToolId.Java,SourceKind.Native),
            (ToolId.CMake,SourceKind.Native),(ToolId.Ninja,SourceKind.Native),(ToolId.Gradle,SourceKind.Native),
            (ToolId.Flutter,SourceKind.Native),(ToolId.Codex,SourceKind.WinGet)})
        {
            var release=await catalog.Resolve(id,"",source,false,cancel);
            Check(release.Version.Length!=0 && (release.Format==PackageFormat.WinGet||release.Files.Length>0),
                $"{id} {source} {release.Version}, {release.Files.Length} files, {release.KnownBytes} bytes, all lengths known {release.SizeKnown}");
            if(!download || source==SourceKind.WinGet || id is not (ToolId.Codex or ToolId.Node or ToolId.Acp or ToolId.Npm or ToolId.Ninja))continue;
            foreach(var file in release.Files)
            {
                string downloaded=await transport.Download(id,file,cache,null,cancel);
                await PackageTransport.Verify(downloaded,file,cancel);
                Check(File.Exists(downloaded),"Publisher digest confirmed for "+file.Name);
            }
        }
    }
}
