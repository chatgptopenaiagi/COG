using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

namespace Cog;

public static class EvidenceText
{
    // Commands are compiled into COG. Diagnostics never collect the process environment,
    // a user's build logs, an API response, an auth file, or arbitrary shell input.
    public static string Clean(string? input,string scratch="")
    {
        if(string.IsNullOrEmpty(input))return "";
        string text=input[..Math.Min(input.Length,32768)];
        if(scratch!="")text=text.Replace(scratch,"[work]",StringComparison.OrdinalIgnoreCase);
        foreach(string value in new[]{Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),LocalData.Root})
            if(value.Length>3)text=text.Replace(value,"[local]",StringComparison.OrdinalIgnoreCase);
        text=Regex.Replace(text,@"\x1b\[[\d;]*[a-zA-Z]","");
        var rows=new List<string>();
        foreach(string line in text.Split('\n').Take(60))
        {
            string row=line.TrimEnd('\r');
            if(Regex.IsMatch(row,@"(?i)sk-[\w-]{8}|gh[pousr]_|github_pat_|eyJ[\w-]*\.|-----BEGIN|password|credential|(?:bearer|basic)\s+[\w.-]+|access.?token|token\s*[:=]|api.?key|secret|://[^/\s]*@|authorization\s*:"))
                rows.Add("[sensitive line withheld]");
            else rows.Add(row[..Math.Min(row.Length,512)]);
        }
        var result=string.Join('\n',rows).Trim();
        return result[..Math.Min(result.Length,6144)];
    }
}

public sealed partial class VerificationLab(DevelopmentState state):IInstrumentVerifier
{
    public bool IncludeRustAndroid { get; init; }
    public Task<TestEvidence> Verify(DevelopmentTool selected,bool functional,IProgress<string>? progress,CancellationToken cancel)=>
        Task.Run(async ()=>
        {
            using var scratch=new ProbeEnvironment();
            var run=new Trial(state,selected,scratch.Home,progress,cancel,IncludeRustAndroid);
            return await run.Execute(functional);
        },cancel);

    public static readonly string[] StandardWorkloads=["codex","codex-acp","node","git","python","cl","dotnet","java","kotlin",
        "gradle","rustc","cargo","cmake","ninja","go","dart","flutter","ndk","android-sdk","nvcc","sqlite"];
    sealed class Unavailable(string message):Exception(message);
    sealed class TestFailure(string message):Exception(message);
    sealed partial class Trial(DevelopmentState state,DevelopmentTool tool,string work,IProgress<string>? progress,CancellationToken cancel,bool includeRustAndroid)
    {
        readonly DateTimeOffset started=DateTimeOffset.UtcNow;
        readonly List<RunEvidence> commands=[];
        readonly HashSet<string> targets=[];
        readonly Dictionary<string,string> inputs=[];
        readonly Dictionary<string,string> variables=new(Discovery.Paths);
        ScopedEnvironment scope=new();
        VerificationLevel level=VerificationLevel.Discovery;
        string version="";
        string activity="";
        const string Answer="COG_OK_42";
        string FileAt(string file)=>InstallFiles.Child(work,file);
        string DirectoryAt(string child)
        {
            var dir=FileAt(child);Directory.CreateDirectory(dir);return dir;
        }
        void Write(string file,string source)=>File.WriteAllText(FileAt(file),source,new UTF8Encoding(false));
        DevelopmentTool Get(string id,string? required=null,Func<DevelopmentTool,bool>? predicate=null)
        {
            var selected=tool.Id==id?tool:state.Instruments.Where(r=>r.Id==id && r.ActiveAllowed &&
                DevelopmentRegistry.VersionMatches(r.Version,required) && (predicate==null || predicate(r)))
                .OrderByDescending(r=>r.Preferred).ThenByDescending(r=>r.OnPath&&!r.Shadowed)
                .ThenByDescending(r=>r.Evidence is EvidenceKind.RegisteredDigest or EvidenceKind.ManagedDigest)
                .ThenByDescending(r=>r.Architecture==Tools.Platform).ThenByDescending(r=>Discovery.ParseVersion(r.Version))
                .FirstOrDefault();
            if(selected==null || !selected.ActiveAllowed)
                throw new Unavailable("This test needs a verified "+DevelopmentCatalog.Get(id).Name+
                    (string.IsNullOrEmpty(required)?"":" "+required)+". Review its installation and identity first.");
            Remember(selected);
            return selected;
        }
        void Remember(DevelopmentTool dependency)
        {
            if(dependency.Key!=tool.Key && dependency.Fingerprint.Length==64)
                inputs[dependency.Key]=dependency.Fingerprint;
        }
        async Task Activate(params DevelopmentTool[] additional)
        {
            scope=await new ToolActivation(state).Prepare([tool,..additional],cancel);
            foreach(var input in scope.Tools)Remember(input);
        }
        async Task<string> Run(string check,string path,string[] arguments,string expected="",int timeout=40,string? input=null,
            bool hideOutput=false,bool isolated=true,string? label=null)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report(tool.Name+"   •   "+check);
            string exe=Path.GetFileName(path);
            string shell=Processes.WindowsPowerShell;
            if(path.EndsWith(".ps1",StringComparison.OrdinalIgnoreCase) && state.Select("powershell",">=7") is {ActiveAllowed:true} host)
            {
                await DevelopmentIdentity.Recheck(host,cancel);
                Remember(host);
                shell=host.Path;
            }
            var psi=Path.GetExtension(path).ToLowerInvariant() is ".js" or ".mjs" or ".cjs"?
                Processes.StartInfo(Get("node").Path,[path,..arguments]):Processes.Tool(path,arguments,shell);
            psi.WorkingDirectory=work;
            if(isolated)ToolActivation.Minimal(psi);
            ProbeEnvironment.Isolate(psi,DirectoryAt("codex-home"));
            scope.Apply(psi);
            if(tool.Id is "gradle" or "kotlin" && (JvmPath.UnsafeForBatch(path) ||
                JvmPath.UnsafeForBatch(psi.Environment.TryGetValue("JAVA_HOME",out var javaHome)?javaHome??"":"")))
                throw new Unavailable(JvmPath.LocationHelp);
            foreach(string k in new[]{"TEMP","TMP"})psi.Environment[k]=DirectoryAt("tmp");
            psi.Environment["CI"]="true";
            psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"]="1";
            psi.Environment["DOTNET_NOLOGO"]="1";
            psi.Environment["DOTNET_CLI_HOME"]=DirectoryAt("dotnet");
            psi.Environment["DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE"]="true";
            // pip.exe starts its own interpreter, even when Python itself is
            // not selected for this test. Never write into a verified tree.
            if(tool.Id is "python" or "pip" or "py")
            {
                psi.Environment["PYTHONDONTWRITEBYTECODE"]="1";
                psi.Environment["PYTHONPYCACHEPREFIX"]=DirectoryAt("python-cache");
                psi.Environment["PYTHONNOUSERSITE"]="1";
                psi.Environment["PIP_CONFIG_FILE"]="NUL";
                psi.Environment["PIP_NO_INDEX"]="1";
                psi.Environment["PIP_DISABLE_PIP_VERSION_CHECK"]="1";
            }
            psi.Environment["DART_SUPPRESS_ANALYTICS"]="true";
            psi.Environment["FLUTTER_SUPPRESS_ANALYTICS"]="true";
            psi.Environment["FLUTTER_NO_UPDATE_CHECK"]="true";
            psi.Environment["ANDROID_USER_HOME"]=DirectoryAt("android");
            if(tool.Id=="android")AndroidTools.Isolate(psi,work);
            psi.Environment["GRADLE_USER_HOME"]=DirectoryAt("gradle-home");
            psi.Environment["GIT_TERMINAL_PROMPT"]="0";
            psi.Environment["GIT_CONFIG_NOSYSTEM"]="1";psi.Environment["GIT_CONFIG_GLOBAL"]="NUL";
            psi.Environment["RUSTUP_AUTO_INSTALL"]="0";
            psi.Environment["RUSTUP_NO_UPDATE_CHECK"]="1";
            psi.Environment["GOTOOLCHAIN"]="local";
            psi.Environment["GOPROXY"]="off";
            psi.Environment["GOSUMDB"]="off";
            psi.Environment["GOENV"]="off";
            foreach(var pair in variables)psi.Environment[pair.Key]=pair.Value;
            var watch=Stopwatch.StartNew();
            var result=await Processes.Run(psi,timeout,cancel,131072,true);
            cancel.ThrowIfCancellationRequested();
            bool passes=result.ExitCode==0 && !result.TimedOut && (expected==""||result.Output.Contains(expected,StringComparison.OrdinalIgnoreCase));
            commands.Add(new(check,tool.Id,hideOutput?"":EvidenceText.Clean(result.StandardOutput,work),
                hideOutput?"":EvidenceText.Clean(result.StandardError,work),result.ExitCode,watch.ElapsedMilliseconds,
                expected==""?"Exit 0":"Exit 0 and "+expected,passes,EvidenceText.Clean(label??exe+" "+string.Join(" ",arguments),work)));
            if(!passes)throw new TestFailure(check+(result.TimedOut?" reached the time limit.":result.ExitCode!=0?
                " failed with exit "+result.ExitCode+".":" produced unexpected output."));
            return result.Output;
        }
        void Check(string check,bool success,string detail)
        {
            commands.Add(new(check,tool.Id,success?detail:"",success?"":detail,null,0,detail,success));
            if(!success)throw new TestFailure(check+" failed.");
        }
        async Task Native(string file,string? expected=null)
        {
            string path=FileAt(file);
            Check("Compiled program",DevelopmentSources.SafeFile(path),"A new executable exists in the test directory.");
            level=VerificationLevel.Compilation;
            using var input=File.OpenRead(path);
            using var binary=new PEReader(input);
            var machine=binary.PEHeaders.CoffHeader.Machine;
            string actual=machine switch { Machine.I386=>"x86",Machine.Amd64=>"x64",Machine.Arm64=>"arm64",_=>"unknown" };
            Check("PE header",actual==(expected??Tools.Platform),"Expected "+(expected??Tools.Platform)+", observed "+actual+".");
            await Run("Run new program",path,[],Answer,90);
            targets.Add("Windows "+actual);
            level=VerificationLevel.Target;
        }
        public async Task<TestEvidence> Execute(bool functional)
        {
            var test=functional?tool.Definition.Test:Workload.None;
            activity=test==Workload.None?"Diagnostic":test.ToString();
            TestEvidence Finish(ToolCondition status,string summary)=>new(Guid.NewGuid(),tool.Key,tool.Id,tool.Fingerprint,
                started,level,status,activity,EvidenceText.Clean(summary,work),[..commands],[..targets],version,inputs);
            try
            {
                if(!tool.Available)return Finish(tool.Condition,tool.Limitation);
                if(test==Workload.None && !tool.Definition.CanProbe)
                    return Finish(ToolCondition.PartiallyVerified,"This provider offers file or package discovery only.");
                if(!tool.ActiveAllowed)throw new Unavailable("Confirm the file's origin and SHA-256 before running this check.");
                await DevelopmentIdentity.Recheck(tool,cancel);
                level=VerificationLevel.Identification;
                switch(test)
                {
                    case Workload.None:await Diagnostic();break;
                    case Workload.C:
                    case Workload.Cpp:await CPrograms();break;
                    case Workload.CMakeNinja:await CMakeNinja();break;
                    case Workload.DotNet:await DotNet();break;
                    case Workload.Java:
                    case Workload.Kotlin:
                    case Workload.Gradle:await Jvm(test);break;
                    case Workload.Rust:
                    case Workload.Cargo:await Rust(test);break;
                    case Workload.Flutter:
                    case Workload.Dart:await Flutter(test);break;
                    case Workload.AndroidNdk:await Ndk();break;
                    case Workload.AndroidApk:await Apk();break;
                    case Workload.Cuda:await Cuda();break;
                    case Workload.Go:await Go();break;
                    default:await Interpreter(test);break;
                }
                if(level<VerificationLevel.Execution)throw new TestFailure("The test did not reach its execution check.");
                await DevelopmentIdentity.Recheck(tool,cancel);
                foreach(string key in inputs.Keys)
                    await DevelopmentIdentity.Recheck(state.Find(key)??throw new Unavailable("An input could not be verified."),cancel);
                return Finish(ToolCondition.Verified,activity+" completed. "+level+" verified.");
            }
            catch(OperationCanceledException){throw;}
            catch(Unavailable e){return Finish(level>=VerificationLevel.Execution?ToolCondition.PartiallyVerified:ToolCondition.ExternalLimitation,e.Message);}
            catch(TestFailure e){return Finish(ToolCondition.VerificationFailed,e.Message);}
            catch(InvalidOperationException e){return Finish(ToolCondition.ExternalLimitation,e.Message);}
            catch(Exception e) when(e is IOException or BadImageFormatException or UnauthorizedAccessException or InvalidDataException)
            {return Finish(ToolCondition.VerificationFailed,"An artifact or directory could not be validated. Check file access and available storage.");}
        }
        async Task Diagnostic()
        {
            var needs=new List<DevelopmentTool>();
            foreach(string id in tool.Definition.Needs)
                if(id is "java" or "node" or "git")needs.Add(Get(id));
            if(tool.Id is "codex" or "mcp" or "app-server" && tool.Architecture=="Script")needs.Add(Get("node"));
            if(tool.Id is "sdkmanager" or "avdmanager" or "d8" or "apksigner" or "apkanalyzer")needs.Add(Get("java"));
            await Activate([..needs]);
            string output=await Run("Diagnostic command",tool.Path,tool.Definition.Diagnostic,timeout:60);
            if(string.IsNullOrWhiteSpace(output))throw new TestFailure("The diagnostic returned no identification data.");
            if(tool.Id is "app-server" or "mcp")Check("CLI help",output.Contains("Usage:",StringComparison.OrdinalIgnoreCase),"Command help contains usage.");
            if(tool.Id!="dotnet" && tool.Definition.Diagnostic.Any(a=>a.Contains("version",StringComparison.OrdinalIgnoreCase)))
                version=DevelopmentSources.CleanVersion(output);
            level=VerificationLevel.Execution;
        }
    }
}
