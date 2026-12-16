using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Cog;

public enum ScanMode { Quick, Standard, Advanced, Custom }
public enum VerificationLevel { Untested, Discovery, Identification, Execution, Compilation, Runtime, Target, RealDevice }
public enum ToolCondition
{
    Available, Verified, PartiallyVerified, Missing, Incomplete, Damaged, Incompatible, Outdated,
    Shadowed, Disabled, Untested, Unsupported, VerificationFailed, ExternalLimitation, RecoveryRequired
}
public enum EvidenceKind { Located, Metadata, RegisteredDigest, ManagedDigest, SignedPublisher, Approved, PackageEntry }
public enum ActivationKind { Directory, Java, Python, Conda, Rustup, Msvc, Cuda, Android, Ndk, Flutter, Wrapper, Metadata }
public enum Workload
{
    None, C, Cpp, DotNet, Python, Java, Kotlin, Gradle, Rust, Cargo, Flutter, Dart, AndroidNdk, AndroidApk, Cuda,
    Go, CMakeNinja, SQLite, Node, Git, Codex, Acp
}
public sealed record InstrumentDefinition(string Id,string Name,string Category,string Vendor,string[] Names,string Docs,
    ToolId? Product,Workload Test,string[] Diagnostic,ActivationKind Activation,string[] Needs,string[] Targets)
{
    public bool CanProbe=>Diagnostic.Length>0;
    public string Verification=>Test!=Workload.None?Test.ToString():CanProbe?"Diagnostic command":"File or package metadata";
    public string Installation=>AndroidCatalog.Handles(Id)?"Android SDK manager":
        Id is "rustfmt" or "clippy" or "rustdoc" or "cargo-fmt"?"Rust toolchain":Product?.Label()??"Discovery only";
    public string Repair=>Id switch
    {
        "rustfmt" or "clippy"=>"Rustup or private toolchain", "system-image"=>"Android SDK manager",
        _ when AndroidCatalog.Handles(Id)=>"Android SDK manager",
        _ when Product!=null=>"Installation Center",_=>"Reselect or rescan"
    };
}
public sealed record DevelopmentTool
{
    public required string Key {get;init;}
    public required string Id {get;init;}
    public required string Path {get;init;}
    public string Root {get;init;}="";
    public string Sdk {get;init;}="";
    public string EnvironmentRoot {get;init;}="";
    public string Version {get;init;}="";
    public string Architecture {get;init;}="";
    public string[] Architectures {get;init;}=[];
    public string Package {get;init;}="";
    public string Source {get;init;}="";
    public Ownership Owner {get;init;}
    public string Variant {get;init;}="";
    public string Fingerprint {get;init;}="";
    public long Length {get;init;}
    public DateTime LastWriteUtc {get;init;}
    public EvidenceKind Evidence {get;init;}
    public ToolCondition Condition {get;init;}
    public VerificationLevel Level {get;init;}
    public bool OnPath {get;init;}
    public bool Shadowed {get;init;}
    public bool Preferred {get;init;}
    public string[] Alternatives {get;init;}=[];
    public DateTimeOffset Checked {get;init;}
    public DateTimeOffset? LastSuccess {get;init;}
    public string[] Capabilities {get;init;}=[];
    public Dictionary<string,string> VerifiedInputs {get;init;}=[];
    public int? LastExitCode {get;init;}
    public string LastTest {get;init;}="";
    public string Limitation {get;init;}="";
    public string Action {get;init;}="";
    public string Update {get;init;}="";
    public string VersionConstraint {get;init;}="";
    [JsonIgnore] public InstrumentDefinition Definition=>DevelopmentCatalog.Get(Id);
    public string Name=>Definition.Name;
    public string Category=>Definition.Category;
    public string Vendor=>Definition.Vendor;
    public string Activation=>Definition.Activation.ToString();
    public string[] Dependencies=>Definition.Needs;
    public string[] TargetPlatforms=>Definition.Targets;
    public string[] RequiredEnvironment=>Definition.Activation switch
    {
        ActivationKind.Java=>["JAVA_HOME"],ActivationKind.Rustup=>["CARGO_HOME","RUSTUP_HOME"],
        ActivationKind.Android=>["ANDROID_HOME"],ActivationKind.Ndk=>["ANDROID_NDK_HOME"],
        ActivationKind.Cuda=>["CUDA_PATH"],ActivationKind.Msvc=>["INCLUDE","LIB"],_=>[]
    };
    public string Recovery=>Owner==Ownership.CogManaged?"Restore a verified private version.":"Revert COG selection. External software remains under its owner.";
    [JsonIgnore] public bool Available=>Level!=VerificationLevel.Untested && Condition is not (ToolCondition.Incomplete or ToolCondition.Missing or ToolCondition.Damaged or
        ToolCondition.Disabled or ToolCondition.Incompatible or ToolCondition.RecoveryRequired or ToolCondition.Unsupported);
    [JsonIgnore] public bool ActiveAllowed=>Available && Evidence>=EvidenceKind.RegisteredDigest && Fingerprint.Length==64;
    [JsonIgnore] public string StateLabel=>Condition switch
    {
        ToolCondition.PartiallyVerified=>"Partial",ToolCondition.VerificationFailed=>"Test failed",
        ToolCondition.ExternalLimitation=>"External limit",ToolCondition.RecoveryRequired=>"Recovery",_=>Condition.ToString()
    };
    [JsonIgnore] public string DiscoveryLabel=>Shadowed?"Shadowed":OnPath?"On PATH":"Scoped";
    public static string Identity(string id,string path)=>Convert.ToHexStringLower(SHA256.HashData(
        Encoding.UTF8.GetBytes(id+"\0"+System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path)).ToUpperInvariant())));
    public override string ToString()=>Name+"   "+Version+"   "+Variant;
}
public sealed record ScanRequest(ScanMode Mode,string CodexHome,string Project="",string Folder="",int Depth=4,string PreferredCli="");
public sealed record ScanResult(DevelopmentTool[] Instruments,string[] Notes,long BaselineRevision,int Visited,TimeSpan Duration);
public sealed record ScanProgress(int Locations,int Instruments,string Phase);
public sealed record ToolFinding(string What,string Impact,string Recommendation,string Recovery);
public sealed record RunEvidence(string Check,string Tool,string Stdout,string Stderr,int? ExitCode,long Milliseconds,string Expectation,bool Passed,string Command="");
public sealed record TestEvidence(Guid Id,string ToolKey,string ToolId,string Fingerprint,DateTimeOffset Started,
    VerificationLevel Level,ToolCondition Condition,string Activity,string Outcome,RunEvidence[] Commands,string[] Targets,string Version="",
    Dictionary<string,string>? Inputs=null);
public interface IInstrumentProvider
{
    IEnumerable<InstrumentDefinition> Definitions();
}
public interface IInstrumentDiscovery
{
    Task<ScanResult> Discover(ScanRequest request,IProgress<ScanProgress>? progress,CancellationToken cancel);
}
public interface IInstrumentVerifier
{
    Task<TestEvidence> Verify(DevelopmentTool selected,bool functional,IProgress<string>? progress,CancellationToken cancel);
}
public sealed record CapabilityReport(string Id,string Name,string Category,string Identification,string Functional,
    string Installation,string Repair,string[] Targets,string Documentation);
