using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Cog;

public sealed record ToolRequirement(string Id,string Version="",bool Optional=false,string Detail="",string Variant="")
{
    public string Name=>DevelopmentCatalog.Get(Id).Name;
    public string Display=>Name+(Version==""?"":" "+Version)+(Optional?" • optional":"");
    public override string ToString()=>Display;
}
public sealed record Resolution(ToolRequirement Requirement,DevelopmentTool? Tool,ToolCondition Condition,string Decision)
{
    public bool Satisfied=>Tool is {Available:true} && Condition!=ToolCondition.Incompatible;
    public string Label=>Requirement.Display+"    "+(Satisfied?Tool!.Version+"  "+Tool.StateLabel:Condition.ToString());
    public ToolId? Product=>DevelopmentCatalog.Get(Requirement.Id).Product;
}
public sealed record ActivationChoice(string[] Keys,string Profile="",HostMode? Terminal=null,bool NoAltScreen=false,
    bool IncludeProjectGuidance=false);

// Evaluate the selected versions, not every record with a similar name.
// A diagnostic cannot stand in for a provider's functional workload.
public sealed record GoalReadiness(int Required,int Located,int Tested,int Failed,int Unresolved,int MetadataOnly)
{
    public bool Complete=>Required>0 && Tested==Required;
    public string Label=>Required==0?"No required tools":
        Failed!=0?Failed+" failed check"+(Failed==1?"":"s"):
        Unresolved!=0?Unresolved+" to resolve":
        Complete?"Checks passed":Tested>0?"Partially tested":
        MetadataOnly==Required?"Inventory only":"Ready to test";
    public string Detail=>$"{Located} of {Required} located   •   {Tested} passed"+
        (MetadataOnly>0?$"   •   {MetadataOnly} inventory only":"");
    public static GoalReadiness Measure(IEnumerable<Resolution> rows)
    {
        int required=0,located=0,passed=0,failed=0,unresolved=0,inventory=0;
        foreach(var result in rows.Where(r=>!r.Requirement.Optional))
        {
            required++;
            if(!result.Satisfied || result.Tool is not {} tool){unresolved++;continue;}
            located++;
            if(result.Condition==ToolCondition.VerificationFailed){failed++;continue;}
            if(result.Condition==ToolCondition.ExternalLimitation){unresolved++;continue;}
            if(tool.Definition.Test==Workload.None && !tool.Definition.CanProbe){inventory++;continue;}
            if(result.Condition==ToolCondition.Verified && tool.Level>=VerificationLevel.Execution &&
                (tool.Definition.Test==Workload.None || tool.Capabilities.Contains(tool.Definition.Test.ToString())))passed++;
        }
        return new(required,located,passed,failed,unresolved,inventory);
    }
}

public sealed record EnvironmentRecipe(string Id,string Name,ToolRequirement[] Requires,string Project="",
    HostMode? Terminal=null,bool NoAltScreen=false,bool VerifyWorkloads=true)
{
    public override string ToString()=>Name;
    static readonly Regex Constraint=new(@"\A[ <>=^~|*0-9.+xX-]{0,80}\z",RegexOptions.CultureInvariant);
    public void Validate()
    {
        if(Id==null || !Regex.IsMatch(Id,@"\A[a-z0-9-]{1,48}\z") || Name==null || Name.Trim().Length is 0 or >80 ||
           Name.Any(char.IsControl) || Requires==null || Requires.Length is 0 or >160 || Project==null ||
           Project.Length>0 && !DevelopmentSources.LocalPath(Project) || Terminal is {} host && !Enum.IsDefined(host))
            throw new InvalidDataException("Choose a profile name, a local project or no project, and at least one development tool.");
        foreach(var r in Requires)
            if(r==null || !DevelopmentCatalog.Items.ContainsKey(r.Id) || !Constraint.IsMatch(r.Version) ||
                r.Variant is not ("" or "Conda" or "System" or "IDE" or "Virtual environment" or "Rustup proxy"))
                throw new InvalidDataException("Choose a known tool and a numeric version or supported version range.");
        if(Requires.Select(i=>i.Id).Distinct().Count()!=Requires.Length)
            throw new InvalidDataException("Choose a single version requirement per tool.");
    }
    public byte[] Export()
    {
        Validate();
        // Keep custom names, projects, selections, and executable locations on this computer.
        return JsonSerializer.SerializeToUtf8Bytes(new Portable(1,Requires.Select(r=>
            new Need(r.Id,r.Version,r.Optional,r.Variant)).ToArray(),Terminal,NoAltScreen,VerifyWorkloads),DevelopmentRegistry.Options);
    }
    sealed record Need(string Id,string Version,bool Optional,string Variant);
    sealed record Portable(int Schema,Need[] Requires,HostMode? Terminal,bool NoAltScreen,bool VerifyWorkloads);
    public static EnvironmentRecipe Import(string file,string display="Imported profile")
    {
        using var input=File.OpenRead(file);
        if(input.Length>256*1024)throw new InvalidDataException("The selected profile is too large.");
        var options=new JsonSerializerOptions(DevelopmentRegistry.Options){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
        var data=JsonSerializer.Deserialize<Portable>(input,options)??throw new InvalidDataException();
        if(data.Schema!=1 || data.Requires==null)throw new InvalidDataException("Unsupported profile format.");
        var result=new EnvironmentRecipe(Guid.NewGuid().ToString("N"),display,data.Requires.Select(r=>
            new ToolRequirement(r.Id,r.Version,r.Optional,Variant:r.Variant)).ToArray(),"",data.Terminal,data.NoAltScreen,data.VerifyWorkloads);
        result.Validate();return result;
    }
    static EnvironmentRecipe Create(string id,string name,string list)
    {
        var tools=list.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(token=>
        {
            var fields=token.TrimStart('?').Split('@',2);
            return new ToolRequirement(fields[0],fields.ElementAtOrDefault(1)??"",token.StartsWith('?'));
        }).ToArray();
        return new(id,name,tools);
    }
    public static IReadOnlyList<EnvironmentRecipe> BuiltIns {get;}=
    [
        Create("basic","Codex Basic","codex ?git ?powershell@>=7"),
        Create("ai","AI-assisted development","codex codex-acp node ?git ?python ?ollama ?torch ?onnx"),
        Create("windows","Windows software","cl windows-sdk msbuild ?dotnet ?git"),
        Create("native","C and C++","cl windows-sdk cmake ninja ?git"),
        Create("python","Python applications","python@>=3 pip ?venv ?uv"),
        Create("science","Scientific Python","python@>=3 ?conda ?jupyter ?mamba ?torch"),
        Create("dotnet",".NET development","dotnet dotnet-sdk ?git"),
        Create("android","Android applications","android-sdk sdkmanager platform build-tools java@>=17 ?adb ?ndk ?studio"),
        Create("flutter","Flutter development","flutter dart git ?java@>=17 ?android-sdk ?cl"),
        Create("rust","Rust development","rustc cargo cl windows-sdk ?rustup ?rustfmt ?clippy"),
        Create("jvm","Java and Kotlin","java javac kotlin ?gradle ?maven"),
        Create("web","Websites","node npm npx ?git ?typescript ?browser"),
        Create("cuda","CUDA development","nvidia-smi nvcc cl windows-sdk ?cuda-runtime"),
        Create("database","Database applications","sqlite ?psql ?mysql ?sqlcmd"),
        Create("multi","Multiplatform software","flutter dart git android-sdk java@>=17 cl windows-sdk"),
        Create("game","Games in C++","cl windows-sdk cmake ninja ?git ?dotnet"),
        Create("automation","Personal automation","powershell@>=7 ?python ?git"),
        Create("go","Go applications","go ?git")
    ];
    public string Editable=>string.Join(Environment.NewLine,Requires.Select(r=>
        (r.Optional?"?":"")+r.Id+(r.Version==""?"":" "+r.Version)+(r.Variant==""?"":":"+r.Variant)));
    public static ToolRequirement[] Parse(string list)
    {
        var result=new List<ToolRequirement>();
        foreach(string row in list.Split(['\r','\n',','],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts=row.TrimStart('?').Split(':',2,StringSplitOptions.TrimEntries);
            string[] fields=parts[0].Split(' ',2,StringSplitOptions.TrimEntries);
            result.Add(new(fields[0],fields.ElementAtOrDefault(1)??"",row.StartsWith('?'),Variant:parts.ElementAtOrDefault(1)??""));
        }
        return [..result];
    }
}
public static class DevelopmentResolver
{
    public static Resolution[] Resolve(DevelopmentState state,IEnumerable<ToolRequirement> needs,ActivationChoice? choice=null)
    {
        var resolved=new List<Resolution>();
        foreach(var requirement in needs.Distinct())
        {
            string id=requirement.Id;
            var rows=state.Instruments.Where(r=>r.Id==id && r.Variant!="ACP dependency").ToArray();
            if(requirement.Variant!="")rows=rows.Where(r=>r.Variant.Contains(requirement.Variant,StringComparison.OrdinalIgnoreCase)).ToArray();
            var compatible=rows.Where(r=>DevelopmentRegistry.VersionMatches(r.Version,requirement.Version)).ToArray();
            var candidate=compatible.OrderByDescending(r=>r.Available)
                .ThenByDescending(r=>choice?.Keys.Contains(r.Key)==true).ThenByDescending(r=>r.Preferred)
                .ThenByDescending(r=>r.ActiveAllowed).ThenByDescending(r=>r.OnPath&&!r.Shadowed)
                .ThenByDescending(r=>r.Evidence is EvidenceKind.RegisteredDigest or EvidenceKind.ManagedDigest)
                .ThenByDescending(r=>r.Architecture==Tools.Platform)
                .ThenByDescending(r=>r.Level).ThenByDescending(r=>Discovery.ParseVersion(r.Version))
                .ThenBy(r=>r.Path,Discovery.Paths).FirstOrDefault();
            if(candidate==null)
            {
                var stage=rows.Length==0?ToolCondition.Missing:ToolCondition.Incompatible;
                var reason=stage==ToolCondition.Missing?"No installation found. Scan its folder or select an installation plan.":
                    "No confirmed match. Detected "+string.Join(", ",rows.Select(i=>i.Version==""?"unknown version":i.Version).Distinct().Take(8))+".";
                resolved.Add(new(requirement,null,stage,reason));
            }
            else resolved.Add(new(requirement,candidate,candidate.Condition,candidate.Limitation!=""?candidate.Limitation:
                candidate.ActiveAllowed?"Matching local selection.":"Check the path and approve this identity before running it."));
        }
        // Pair the SDK metadata with its actual host. Selecting a matching
        // global.json version on disk must not activate another dotnet.exe.
        int host=resolved.FindIndex(r=>r.Requirement.Id=="dotnet");
        var sdk=resolved.FirstOrDefault(r=>r.Requirement.Id=="dotnet-sdk" && r.Satisfied)?.Tool;
        if(host>=0 && sdk is {Root.Length:>0})
        {
            var match=state.Instruments.FirstOrDefault(t=>t.Id=="dotnet" && t.Available &&
                Discovery.Paths.Equals(Path.GetDirectoryName(t.Path),sdk.Root) &&
                DevelopmentRegistry.VersionMatches(t.Version,resolved[host].Requirement.Version));
            if(match!=null)
                resolved[host]=new(resolved[host].Requirement,match,match.Condition,"The selected SDK belongs to this .NET host.");
            else
                resolved[host]=new(resolved[host].Requirement,null,ToolCondition.Incompatible,"The required SDK has no matching .NET host.");
        }
        return [..resolved];
    }
    public static ActivationChoice? Saved(DevelopmentState state,string? project)
    {
        if(DevelopmentSources.LocalPath(project))
        {
            string key=Path.TrimEndingDirectorySeparator(Path.GetFullPath(project!));
            var selected=state.Projects.FirstOrDefault(e=>Discovery.Paths.Equals(key,e.Key)).Value;
            if(selected!=null)return selected;
        }
        return state.Default;
    }
    public static ActivationChoice Choose(IEnumerable<Resolution> results,EnvironmentRecipe? profile=null)
    {
        var items=results.ToArray();
        if(items.Any(r=>!r.Satisfied && !r.Requirement.Optional))
            throw new InvalidOperationException("Resolve the required tools, or individually activate the working tools you want.");
        return new(items.Where(r=>r.Satisfied && (r.Tool!.ActiveAllowed || !r.Requirement.Optional))
            .Select(r=>r.Tool!.Key).Distinct().ToArray(),profile?.Id??"",profile?.Terminal,profile?.NoAltScreen??false);
    }
}
