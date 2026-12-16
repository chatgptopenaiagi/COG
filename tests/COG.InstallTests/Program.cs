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
        if(args.Contains("--development"))await DevelopmentFixtures(profile,token);
        if(args.Contains("--workstation") || args.Contains("--lab"))
            await Workstation(profile,args,token);
        if(args.Contains("--catalog"))await Catalog(cache,args.Contains("--download"),token);
        if(args.Contains("--suppliers"))await SupplierChecks(token);
        if(args.Contains("--languages"))await LanguageArchives(args.Contains("--download"),token);
        if(args.Contains("--packages"))await RealInstallation(cache,token);
        if(args.Contains("--optional"))await OptionalInstallation(args,token);
        if(args.Contains("--evidence"))
        {
            string path=args[Array.IndexOf(args,"--evidence")+1];
            File.WriteAllText(path,JsonSerializer.Serialize(new{utc=DateTimeOffset.UtcNow,checks,passed=Passed},new JsonSerializerOptions{WriteIndented=true}));
        }
        Console.WriteLine($"{checks} installation checks passed.");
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
