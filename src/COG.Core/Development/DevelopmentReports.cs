using System.Text;
using System.Text.RegularExpressions;

namespace Cog;

public static class DevelopmentReports
{
    static string SafeVersion(string value)=>Regex.Match(value,@"^\d{1,6}(?:\.\d{1,10}){0,4}(?:-(?:alpha|beta|rc|dev|preview|msvc)\.?\d{0,4})?").Value;
    static string LocalPath(string path)=>Regex.IsMatch(path,@"(?i)sk-[a-z0-9_-]{10}|gh[pousr]_|github_pat_|eyJ[\w-]*\.|-----BEGIN|password=|secret=|token[ =:]|api.?key[=:]|://|@")
        ?"[withheld]":path;
    public static ToolFinding Explain(DevelopmentTool tool)
    {
        string recovery=tool.Recovery;
        ToolFinding Finding(string what,string impact,string recommendation)=>new(what,impact,recommendation,recovery);
        return tool.Condition switch
        {
            ToolCondition.Missing=>Finding("A recorded file is missing.","This selection cannot start.","Choose a working alternative or locate a new installation."),
            ToolCondition.Incomplete when tool.Id=="system-image"=>Finding("Package metadata is incomplete or inconsistent.",
                "The installed image revision cannot be confirmed.","Review the image in Android SDK Manager. Preserve existing virtual devices."),
            ToolCondition.Incomplete=>Finding("Required package files are incomplete.","Projects that pin this version may fail.",
                "Inspect the package in its original manager. Leave other versions installed."),
            ToolCondition.Damaged=>Finding("The executable or its fingerprint failed validation.","Execution is blocked.",
                "Verify a replacement or restore a working version."),
            ToolCondition.Incompatible=>Finding("The host or selected version is incompatible.","A different target or installation is required.",
                "Select a compatible version for this project."),
            ToolCondition.VerificationFailed=>Finding("A verification step failed.","The requested capability was not proven.",
                "Review the last command and exit code before repairing the affected component."),
            ToolCondition.ExternalLimitation=>Finding("A dependency or external service was unavailable.",
                "The requested check is inconclusive.","Review dependencies and retry."),
            ToolCondition.PartiallyVerified=>Finding("Only some checks were available.","Higher verification levels remain untested.",
                "Inspect the supported tests for this provider."),
            ToolCondition.Disabled=>Finding("This selection is disabled.","No active verification is performed.","Use another verified selection."),
            ToolCondition.RecoveryRequired=>Finding("Recovery is required.","An operation may be incomplete.","Review installation history before making changes."),
            ToolCondition.Unsupported=>Finding("This operation is unsupported.","No test or installation is available.","Review provider documentation."),
            _ when tool.Shadowed=>Finding("Another executable appears first on PATH.","A terminal may use a different installation.",
                "Use the explicit path or activate this selection in COG."),
            _ when tool.Update!=""=>Finding("An update is available.","An update may affect compatibility.","Review release notes and the proposed installation plan."),
            _ when tool.Condition==ToolCondition.Verified=>Finding("The recorded check passed.","Only the recorded level was tested.",
                "Recheck after an update or a toolchain change."),
            _ when tool.Level==VerificationLevel.Untested=>Finding("This record requires a scan.","A location is not proof of installation.","Run discovery."),
            _ when !tool.ActiveAllowed=>Finding("Metadata only.","No functional result is implied.",
                tool.Definition.CanProbe || tool.Definition.Test!=Workload.None?"Review identity before active verification.":"Review the package in its owner application."),
            _=>Finding("The file was identified.","Compilation and runtime support are untested.","Run an applicable diagnostic or workload.")
        };
    }
    static string Name(DevelopmentTool tool)=>tool.Id switch
    {
        "python" when tool.Variant=="Conda"=>"Python (Conda)",
        "python" when tool.Variant=="Virtual environment"=>"Python (virtual environment)",
        "java" when tool.Variant.StartsWith("IDE")=>"Java (IDE)",
        "codex" when tool.Variant=="ACP dependency"=>"Codex (ACP dependency)",
        "codex" when tool.Architecture=="Script"=>tool.Name+" ("+(Path.GetExtension(tool.Path).ToLowerInvariant() switch
            {".ps1"=>"PowerShell",".cmd"=>"CMD",_=>"npm entry"})+")",
        "cargo" or "rustc" when tool.Variant.StartsWith("Rustup proxy")=>tool.Name+" (Rustup proxy)",
        _=>tool.Name
    };
    public static string Describe(DevelopmentTool t)
    {
        var finding=Explain(t);
        var text=new StringBuilder(t.Name+"   "+t.Version+"   •   "+t.StateLabel+"   •   Level "+(int)t.Level+"  "+t.Level)
            .AppendLine().AppendLine(t.Path)
            .AppendLine(t.Owner.Label()+"   •   "+t.Source+"   •   "+t.DiscoveryLabel)
            .AppendLine("Installation   "+t.Root)
            .AppendLine("Activation   "+t.Activation+(t.RequiredEnvironment.Length==0?"":"    "+string.Join(", ",t.RequiredEnvironment)))
            .AppendLine("Identity   "+t.Evidence+(t.Architecture!=""?"   •   "+t.Architecture:""))
            .AppendLine("Checked   "+t.Checked.ToLocalTime().ToString("g"));
        if(t.Fingerprint.Length>0)text.AppendLine("SHA-256   "+t.Fingerprint);
        if(t.Package!="")text.AppendLine("Package   "+t.Package);
        if(t.Sdk!="")text.AppendLine("SDK   "+t.Sdk);
        if(t.LastSuccess!=null)text.AppendLine("Last success   "+t.LastSuccess?.ToLocalTime().ToString("g")+"  "+t.LastTest);
        if(t.Architectures.Length>0)text.AppendLine("Targets   "+string.Join(", ",t.Architectures));
        if(t.Update!="")text.AppendLine("Available   "+t.Update);
        if(t.Limitation!="")text.AppendLine(t.Limitation);
        if(t.Action!="")text.AppendLine(t.Action);
        return text.AppendLine().AppendLine(finding.What+" "+finding.Impact).AppendLine(finding.Recommendation)
            .AppendLine(finding.Recovery).AppendLine().AppendLine("Verification   "+t.Definition.Verification)
            .AppendLine("Installation   "+t.Definition.Installation).Append("Repair   "+t.Definition.Repair).ToString();
    }
    public static string History(IEnumerable<TestEvidence> evidence)
    {
        var text=new StringBuilder();
        foreach(var run in evidence.OrderByDescending(e=>e.Started).Take(20))
        {
            text.AppendLine($"{run.Started.ToLocalTime():g}   {run.Activity}   •   {run.Level}   •   {run.Outcome}");
            foreach(var command in run.Commands)
            {
                text.AppendLine().AppendLine($"{command.Check}   {(command.Passed?"Pass":"Failed")}  {command.Milliseconds} ms"+
                    (command.ExitCode==null?"":"   exit "+command.ExitCode)).AppendLine(command.Command)
                    .AppendLine("Expected   "+command.Expectation);
                if(command.Stdout!="")text.AppendLine("Output   "+command.Stdout);
                if(command.Stderr!="")text.AppendLine("Errors   "+command.Stderr);
            }
            text.AppendLine();
        }
        return text.Length==0?"No commands recorded for this selection.":text.ToString();
    }
    static string Targets(DevelopmentTool t)
    {
        var observed=t.Architectures.Where(n=>Regex.IsMatch(n,@"\A(?:Windows (?:x64|x86|arm64)|Android API \d{2,3}|NVIDIA sm_\d+|Flutter test engine|JVM|armeabi-v7a|arm64-v8a|x86|x86_64|riscv64)\z")).ToArray();
        return observed.Length==0?string.Join(", ",t.TargetPlatforms):string.Join(", ",observed);
    }
    public static EngineeringTable Create(DevelopmentState state,IEnumerable<DevelopmentTool> selection,HardwareReport? hardware,
        bool shareable,IEnumerable<Resolution>? requirements=null)
    {
        var selected=selection.OrderBy(t=>t.Category).ThenBy(t=>t.Name).ThenBy(t=>t.Id).ToArray();
        var missing=(requirements??[]).Where(r=>!r.Satisfied && !r.Requirement.Optional).Select(r=>r.Requirement.Name).Distinct().ToArray();
        Dictionary<string,string> summary=new()
        {
            ["Scope"]=shareable?"Shareable • local paths, private labels and raw commands omitted":"Private • includes installation locations",
            ["Operating system"]=$"Windows {(Environment.OSVersion.Version.Build>=22000?11:10)} build {Environment.OSVersion.Version.Build} • {Tools.Platform}",
            ["Inventory"]=$"{selected.Length} of {state.Instruments.Count} records • {selected.Select(t=>t.Category).Distinct().Count()} categories",
            ["Capability checks"]=$"{selected.Count(t=>t.Condition==ToolCondition.Verified)} passed • {selected.Count(t=>t.Level>=VerificationLevel.Compilation && t.Condition==ToolCondition.Verified)} built or ran samples",
            ["Attention"]=$"{selected.Count(t=>t.Shadowed)} shadowed • {selected.Count(t=>!t.Available)} unavailable • {selected.Count(t=>t.Update!="")} updates",
            ["Requirements"]=requirements==null?"No profile or project selected":missing.Length==0?"No unresolved required tools":string.Join(", ",missing),
            ["Interpretation"]="Discovery and identification do not establish compilation, runtime or device support.",
            ["Recovery"]="Use profile backups or restore a verified managed version. Review external changes with the original package manager."
        };
        if(hardware!=null)
        {
            summary["Processor"]=(shareable?"":hardware.Cpu+" • ")+hardware.Cores+" cores • "+hardware.Threads+" logical processors";
            summary["Resources"]=EngineeringTable.Bytes((long)hardware.TotalMemory)+" usable RAM • "+EngineeringTable.Bytes(hardware.DiskFree)+" available on the selected volume";
            summary["Graphics"]=string.Join(" | ",hardware.Adapters.Select(g=>(shareable?"":g.Name+" • ")+g.State+
                (g.DedicatedMiB.HasValue?" • "+g.DedicatedMiB+" MiB":"")+(g.DriverRead?" • driver responding":"")));
        }
        string[] columns=["Instrument","Version","Category","Architecture","Owner","Discovery","Activation","Level","Functional status",
            "Verified targets or provider scope","Selection","Last successful check (UTC)","Available update","Limitations","Recommended action",
            "Recovery","Installation directory","Executable or package file","Recorded checks","Exit"];
        var rows=selected.Select(t=>
        {
            var f=Explain(t);
            string outcome=t.Condition==ToolCondition.Verified?"Check passed":t.StateLabel;
            var evidence=state.Evidence.LastOrDefault(e=>e.ToolKey==t.Key && e.Fingerprint==t.Fingerprint);
            return new[]{Name(t),SafeVersion(t.Version),t.Category,
                t.Architecture is "x86" or "x64" or "arm64" or "arm" or "MSIL" or "Script"?t.Architecture:"",
                t.Owner.Label(),t.DiscoveryLabel,t.Activation,((int)t.Level)+" "+t.Level,outcome,Targets(t),t.Preferred?"Preferred":"Candidate",
                t.LastSuccess?.UtcDateTime.ToString("u")??"",SafeVersion(t.Update),f.What+" "+f.Impact,f.Recommendation,f.Recovery,
                shareable?"[hidden]":LocalPath(t.Root),shareable?"[hidden]":LocalPath(t.Path),
                evidence==null?"":$"{evidence.Commands.Count(c=>c.Passed)} of {evidence.Commands.Length} passed",
                t.LastExitCode?.ToString()??""};
        }).ToArray();
        return new("COG development capability matrix",columns,rows,summary);
    }
    public static EngineeringTable Providers()=>new("COG development providers",
        ["ID","Instrument","Category","Identification","Functional workload","Installation","Recovery","Provider targets","Documentation"],
        DevelopmentCatalog.Capabilities().OrderBy(t=>t.Category).ThenBy(t=>t.Name).Select(t=>
            new[]{t.Id,t.Name,t.Category,t.Identification,t.Functional,t.Installation,t.Repair,string.Join(", ",t.Targets),t.Documentation}).ToArray(),
        new(){["Boundary"]="A supported action is not evidence that a specific installation passed it."});
}
