using System.Text.RegularExpressions;

namespace Cog;

public sealed record AndroidPackage(string Id,string Package,string Version,string Revision);

// Metadata only. The Android CLI remains the installer and license authority.
public sealed class AndroidCatalog
{
    readonly AndroidPackage[] packages;
    AndroidCatalog(AndroidPackage[] packages)=>this.packages=packages;
    public static bool Handles(string id)=>id is "android-sdk" or "cmdline-tools" or "sdkmanager" or "build-tools" or
        "platform" or "platform-tools" or "adb" or "ndk" or "android-cmake";
    public static string Part(string id)=>id switch
    {
        "android-sdk" or "sdkmanager"=>"cmdline-tools","adb"=>"platform-tools",_=>id
    };
    public static AndroidCatalog Parse(string text)
    {
        if(text.Length>=2_097_152)throw new InvalidDataException("The Android catalog is incomplete. Review the current SDK manager.");
        var known=new Dictionary<string,AndroidPackage>(StringComparer.Ordinal);
        // Only stable, exact IDs and numeric revisions. A preview NDK can have a numeric ID but an rc revision.
        const string row=@"(?m)^[ \t]*(cmdline-tools/latest|platform-tools|platforms/android-[0-9]{1,3}(?:\.[0-9]{1,3})?|(?:ndk|build-tools|cmake)/[0-9]{1,10}(?:\.[0-9]{1,10}){1,3})[ \t]+([0-9]{1,10}(?:\.[0-9]{1,10}){0,3})(?:[ \t]|\r?$)";
        foreach(Match match in Regex.Matches(text,row,RegexOptions.NonBacktracking))
        {
            string path=match.Groups[1].Value,revision=match.Groups[2].Value;
            string[] fields=path.Split('/');
            string kind=fields[0] switch{"cmake"=>"android-cmake","platforms"=>"platform",_=>fields[0]};
            string version=kind switch{"platform"=>fields[1][8..],"cmdline-tools" or "platform-tools"=>revision,_=>fields[1]};
            var item=new AndroidPackage(kind,path.Replace('/',';'),version,revision);
            if(known.TryGetValue(path,out var previous) && previous!=item)
                throw new InvalidDataException("Conflicting Android SDK package revisions. Refresh the package list before installing.");
            known[path]=item;
        }
        if(known.Count==0)throw new InvalidDataException("No stable Android SDK packages were recognized. Review the current CLI and its connection.");
        return new([..known.Values]);
    }
    public AndroidPackage? Select(string id,string constraint)
    {
        string part=Part(id);
        var candidates=packages.Where(p=>p.Id==part);
        // Android API 37 means the base API, not an arbitrary newer minor extension.
        if(part=="platform" && Regex.IsMatch(constraint,@"^[0-9]{1,3}$"))
            candidates=candidates.Where(p=>p.Version==constraint || p.Version==constraint+".0");
        else candidates=candidates.Where(p=>DevelopmentRegistry.VersionMatches(p.Version,constraint));
        return candidates.OrderByDescending(p=>p.Version==constraint)
            .ThenByDescending(p=>Discovery.ParseVersion(p.Version.Contains('.')?p.Version:p.Version+".0"))
            .ThenBy(p=>p.Package,StringComparer.Ordinal).FirstOrDefault();
    }
    public static async Task<AndroidCatalog> Read(DevelopmentTool manager,CancellationToken cancel)
    {
        if(manager.Id!="android" || !manager.ActiveAllowed || AndroidTools.Downloader(manager.Path))
            throw new InvalidOperationException("Verify a full Android CLI before querying SDK packages.");
        await DevelopmentIdentity.Recheck(manager,cancel);
        using var scratch=new ProbeEnvironment();
        async Task<string> Query(params string[] args)
        {
            var info=Processes.Tool(manager.Path,args);
            info.WorkingDirectory=scratch.Home;
            ToolActivation.Minimal(info);
            ProbeEnvironment.Isolate(info,scratch.Home);
            AndroidTools.Isolate(info,scratch.Home);
            var outcome=await Processes.Run(info,75,cancel,2_097_152);
            cancel.ThrowIfCancellationRequested();
            if(outcome.ExitCode!=0)
                throw new InvalidOperationException(outcome.TimedOut?"The Android SDK catalog timed out. Check connectivity and retry.":
                    "The Android CLI could not list SDK packages. Check the version, connection and proxy settings.");
            return outcome.StandardOutput;
        }
        if(!AndroidTools.SupportsInstall(await Query("--no-metrics","sdk","install","--help")) ||
            !(await Query("--no-metrics","sdk","list","--help")).Contains("--all",StringComparison.Ordinal))
            throw new InvalidOperationException("This Android CLI does not advertise the required SDK options.");
        string result=await Query("--no-metrics","--sdk="+Path.Combine(scratch.Home,"sdk"),"sdk","list","--all");
        return Parse(result);
    }
}
