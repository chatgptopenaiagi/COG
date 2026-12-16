using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Cog;

public enum ToolId
{
    Codex, Acp, Node, Npm, Npx, PowerShell, Git, GitHub, Python, BuildTools, CMake, Ninja,
    Rust, Cargo, Flutter, Dart, Android, Java, Gradle, Cog, DotNet, Go, Sqlite, Llvm, Ollama, Kotlin
}
public enum Ownership { CogManaged, SystemManaged, UserManaged, PackageManager, Project, Unknown }
public enum Health { Missing, Verified, Damaged, Incompatible, Unsupported, UpdateAvailable, Untested }
public enum PlanAction { Install, Repair, Update, Restore, Verify, Remove }
public enum Requirement { Required, Recommended, Optional }
public enum InstallStage
{
    Discovery, Planning, Downloading, Verifying, Staging, Installing, Configuring, Validating, Activating,
    Completed, Cancelled, Failed, PartiallyCompleted, RollingBack, RolledBack, RecoveryRequired
}
public enum SourceKind { Native, Npm, WinGet }
public enum PackageFormat { Zip, TarGz, NpmTree, WinGet, Setup, Executable, RustComponents, BuildTools }
public static class Tools
{
    public static string Label(this ToolId id) => id switch
    {
        ToolId.Codex => "OpenAI Codex CLI", ToolId.Acp => "Codex ACP", ToolId.Node => "Node.js",
        ToolId.Npm => "npm", ToolId.Npx => "npx", ToolId.PowerShell => "PowerShell 7",
        ToolId.GitHub => "GitHub CLI", ToolId.BuildTools => "Visual Studio Build Tools",
        ToolId.Android => "Android CLI", ToolId.Java=>"Java (JDK)", ToolId.Cog => "COG",
        ToolId.DotNet=>".NET SDK",ToolId.Sqlite=>"SQLite",ToolId.Llvm=>"LLVM",
        _ => id.ToString()
    };
    public static string Label(this Ownership owner) => owner switch
    {
        Ownership.CogManaged => "COG managed", Ownership.SystemManaged => "System managed",
        Ownership.UserManaged => "User managed", Ownership.PackageManager => "Package manager",
        Ownership.Project => "Project managed", _ => "Unassigned"
    };
    public static string? PackageId(this ToolId id) => id switch
    {
        ToolId.Codex=>"OpenAI.Codex", ToolId.PowerShell=>"Microsoft.PowerShell",ToolId.Node=>"OpenJS.NodeJS.LTS",
        ToolId.Git=>"Git.Git", ToolId.GitHub=>"GitHub.cli", ToolId.Python=>"Python.Python.3.15",
        ToolId.BuildTools=>"Microsoft.VisualStudio.BuildTools",ToolId.CMake=>"Kitware.CMake",
        // Rustup's version is independent of rustc and Cargo. Never compare a
        // compiler requirement or update to a WinGet Rustup manager release.
        ToolId.Ninja=>"Ninja-build.Ninja",
        ToolId.Java=>"EclipseAdoptium.Temurin.21.JDK",ToolId.Dart=>"Google.DartSDK",
        ToolId.DotNet=>"Microsoft.DotNet.SDK.10",ToolId.Go=>"GoLang.Go",ToolId.Sqlite=>"SQLite.SQLite",
        ToolId.Ollama=>"Ollama.Ollama",ToolId.Llvm=>"LLVM.LLVM",_=>null
    };
    public static readonly ToolId[] Essentials=[ToolId.Codex,ToolId.Acp];
    public static readonly ToolId[] Standard=[..Essentials,ToolId.Node,ToolId.Npm,ToolId.Npx,ToolId.PowerShell,ToolId.Git,ToolId.GitHub];
    public static string Platform => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
    public static string Version(string value,bool preview=false)
    {
        if(!Regex.IsMatch(value,@"\A\d{1,6}\.\d{1,6}(?:\.\d{1,8}){0,3}(?:[-+][0-9A-Za-z][0-9A-Za-z.-]{0,40})?\z") ||
            !preview && value.Contains('-')) throw new InvalidDataException("Choose a valid version. Pre-release builds require the preview option.");
        return value;
    }
    public static bool Newer(string latest,string installed)
    {
        if(string.IsNullOrEmpty(installed))return false;
        int[] Parts(string v)=>Regex.Matches(v.Split('-')[0],@"\d+").Select(m=>int.TryParse(m.Value,out var n)?n:0).ToArray();
        var a=Parts(latest);var b=Parts(installed);
        for(int i=0;i<Math.Max(a.Length,b.Length);i++)
            if(a.ElementAtOrDefault(i)!=b.ElementAtOrDefault(i))return a.ElementAtOrDefault(i)>b.ElementAtOrDefault(i);
        return !latest.Contains('-') && installed.Contains('-');
    }

    // Only the semver range operators used by supported production locks.
    // Unknown constraints are rejected instead of guessed.
    public static bool Satisfies(string version,string range)
    {
        if(string.IsNullOrWhiteSpace(version))return false;
        static bool Match(string value,string constraint)
        {
            var m=Regex.Match(constraint,@"^(?<cmp>>=|<=|>|<|=|\^|~)?(?<n>\d+(?:\.\d+){0,2})(?:\.[xX*])?$");
            if(!m.Success)return constraint is "*" or "x";
            int[] n=m.Groups["n"].Value.Split('.').Select(int.Parse).ToArray();
            var target=new Version(n[0],n.ElementAtOrDefault(1),n.ElementAtOrDefault(2));
            var parsed=Discovery.ParseVersion(value);
            var v=new Version(parsed.Major,parsed.Minor,Math.Max(0,parsed.Build));
            return m.Groups["cmp"].Value switch
            {
                ">="=>v>=target,"<="=>v<=target,">"=>v>target,"<"=>v<target,
                "^"=>v>=target && v.Major==target.Major && (target.Major!=0 || v.Minor==target.Minor &&
                    (target.Minor!=0 || v.Build==target.Build)),
                "~"=>v>=target && v.Major==target.Major && (n.Length==1 || v.Minor==target.Minor),
                _=>v.Major==target.Major && (n.Length==1 || v.Minor==target.Minor && (n.Length==2 || v.Build==target.Build))
            };
        }
        try
        {
            if(version.Contains('-')||!Regex.IsMatch(version,@"^\d+(\.\d+){1,4}$"))return false;
            return range.Split("||").Any(branch=>Regex.Replace(branch.Trim(),@"([><=~^])\s+","$1")
                .Split(' ',StringSplitOptions.RemoveEmptyEntries) is {Length:>0} checks && checks.All(c=>Match(version,c)));
        }
        catch{return false;}
    }
}

public sealed record ToolStatus(ToolId Id,Health Status,string Version="",string Path="",Ownership Owner=Ownership.Unknown,
    string Detail="",string Architecture="",DateTimeOffset? Verified=null,string Source="",string[]? Capabilities=null)
{
    public bool Working => Status is Health.Verified or Health.UpdateAvailable;
    public ToolId? MissingRuntime {get;init;}
    public string Name => Id.Label();
    public string OwnershipText => Owner.Label();
}
public sealed record Payload(string Name,Uri Url,string Digest,long? Bytes,string Proof,string? NpmLocation=null,long? Unpacked=null)
{
    public string Hash => Digest.Split(':')[1].ToLowerInvariant();
}
public sealed record PackageRelease(ToolId Id,string Version,string Source,string PackageId,PackageFormat Format,
    Payload[] Files,string Notes,DateTimeOffset? Published=null,string[]? NodeRanges=null,string? CodexRange=null,
    string? SuppliedCodex=null,string? LockJson=null,string? BundledNpm=null,string? BundledDart=null)
{
    public long KnownBytes => Files.Sum(f=>f.Bytes??0);
    public bool SizeKnown => Format!=PackageFormat.BuildTools && Files.Length>0 && Files.All(f=>f.Bytes!=null);
    public long SpaceEstimate => Files.Sum(f=>(f.Bytes??16_777_216L)+(f.Unpacked??4*(f.Bytes??16_777_216L)))+16_777_216L;
}
public sealed record InstallRequest(ToolId[] Selection,PlanAction Action=PlanAction.Install,
    IReadOnlyDictionary<ToolId,string>? Versions=null,bool Preview=false,SourceKind Source=SourceKind.Native,
    bool ManagedOnly=false,IReadOnlyDictionary<ToolId,string>? Constraints=null);
public sealed record PlanEntry(ToolId Id,Requirement Role,ToolStatus Current,PackageRelease? Release,ToolId[] Dependencies,
    string Decision,string? ExternalCodex=null,bool Blocked=false)
{
    public bool Changes => Release!=null && !Blocked;
}
public sealed record InstallPlan(InstallRequest Request,long Revision,PlanEntry[] Entries,string RuntimeRoot)
{
    public bool Allowed => Entries.All(e=>!e.Blocked);
    public PlanEntry[] Changes => Entries.Where(e=>e.Changes).ToArray();
    public long KnownBytes => Changes.Sum(e=>e.Release!.KnownBytes);
    public long DiskEstimate => Changes.Sum(e=>e.Release!.SpaceEstimate);
    public bool SizeKnown => Changes.All(e=>e.Release!.SizeKnown);
}
public sealed record InstallProgress(ToolId Id,InstallStage Stage,string Message,long Bytes=0,long? Total=null,
    double BytesPerSecond=0,TimeSpan? Remaining=null);
public interface IReleaseSource
{
    Task<PackageRelease> Resolve(ToolId id,string version,SourceKind source,bool preview,CancellationToken cancel);
    Task<PackageRelease> ResolveRequirement(ToolId id,string version,SourceKind source,bool preview,
        string? constraint,CancellationToken cancel)=>Resolve(id,version,source,preview,cancel);
}
