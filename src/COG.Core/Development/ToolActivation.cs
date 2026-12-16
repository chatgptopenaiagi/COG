using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using static Cog.DevelopmentSources;

namespace Cog;

public sealed class ScopedEnvironment
{
    internal readonly Dictionary<string,string> Values=new(Discovery.Paths);
    internal readonly List<string> Prefix=[];
    internal readonly HashSet<string> Unset=new(Discovery.Paths);
    internal readonly List<DevelopmentTool> Selected=[];
    public IReadOnlyDictionary<string,string> Variables=>Values;
    public IReadOnlyList<string> Directories=>Prefix;
    public IReadOnlyList<DevelopmentTool> Tools=>Selected;
    public string Summary=>string.Join("\n",Selected.Select(s=>s.Name+"   "+s.Version+"   "+s.Path)
        .Concat(Values.Select(v=>v.Key+" = "+v.Value)).Concat(Prefix.Select(p=>"PATH + "+p)));
    internal void Directory(string path)
    {
        if(!SafeDirectory(path))return;
        if(path.Contains(';') || path.Contains('"') || path.Contains('\n') || path.Contains('\r'))
            throw new InvalidDataException("A selected folder cannot be represented in Windows PATH. Choose another location.");
        if(!Prefix.Contains(path,Discovery.Paths))Prefix.Add(path);
    }
    internal void Set(string key,string value)
    {
        if(Values.TryGetValue(key,out var existing) && !Discovery.Paths.Equals(value,existing))
            throw new InvalidOperationException("Multiple choices for "+key+". Select a single version in this environment.");
        Values[key]=value;
    }
    public void Apply(ProcessStartInfo process)
    {
        if(process.UseShellExecute)throw new ArgumentException("Scoped activation needs a directly started process.");
        foreach(string key in Unset)process.Environment.Remove(key);
        foreach(var pair in Values)process.Environment[pair.Key]=pair.Value;
        if(Prefix.Count>0)
        {
            string original=process.Environment.TryGetValue("PATH",out string? current)?current??"":"";
            string updated=string.Join(';',Prefix)+";"+original;
            if(updated.Length>32760)throw new InvalidOperationException("The selected process PATH is too long. Use fewer tool folders.");
            process.Environment["PATH"]=updated;
        }
    }
    internal string Preview()
    {
        var lines=new StringBuilder();
        foreach(string key in Unset)lines.AppendLine("[void]$p.Environment.Remove("+Processes.QuotePs(key)+")");
        foreach(var item in Values)lines.AppendLine("$p.Environment["+Processes.QuotePs(item.Key)+"] = "+Processes.QuotePs(item.Value));
        if(Prefix.Count>0)lines.AppendLine("$p.Environment['PATH'] = "+Processes.QuotePs(string.Join(';',Prefix)+";")+" + $p.Environment['PATH']");
        return lines.ToString();
    }
    public async Task Recheck(CancellationToken cancel)
    {
        foreach(var tool in Selected)await DevelopmentIdentity.Recheck(tool,cancel);
    }
    public async Task<string[]> Test(CancellationToken cancel)
    {
        await Recheck(cancel);
        var results=new List<string>();
        foreach(var file in Selected.Where(r=>Prefix.Contains(Path.GetDirectoryName(CommandPath(r))!,Discovery.Paths)).DistinctBy(r=>r.Path))
        {
            var psi=Processes.StartInfo(Path.Combine(Environment.SystemDirectory,"where.exe"),"/q",Path.GetFileName(file.Path));
            psi.WorkingDirectory=Environment.SystemDirectory;
            Apply(psi);
            var first=(psi.Environment["PATH"]??"").Split(';').Where(LocalPath).Select(d=>Path.Combine(d,Path.GetFileName(file.Path))).FirstOrDefault(File.Exists);
            var check=await Processes.Run(psi,8,cancel);
            cancel.ThrowIfCancellationRequested();
            results.Add((check.ExitCode==0 && Discovery.Paths.Equals(first,CommandPath(file))?"Resolved   ":"Review precedence   ")+file.Name+"   "+file.Path);
        }
        if(results.Count==0)results.Add("No executable folders were selected. Metadata and wrapper files do not activate commands.");
        return [..results];
    }
    internal static string CommandPath(DevelopmentTool tool)=>tool.Id=="android"?AndroidTools.RuntimeName(tool.Path):tool.Path;
}
public sealed class ToolActivation(DevelopmentState state)
{
    public static bool NeedsExecution(DevelopmentTool tool)=>tool.Definition.Activation is not
        (ActivationKind.Metadata or ActivationKind.Wrapper) && tool.Id!="venv";
    public static bool ShouldSelect(DevelopmentTool tool)=>NeedsExecution(tool) && tool.Id is not ("app-server" or "mcp") &&
        tool.Variant!="ACP dependency";
    public async Task<ScopedEnvironment> Resolve(ActivationChoice choice,CancellationToken cancel)
    {
        var items=choice.Keys.Distinct().Select(key=>state.Find(key)??throw new InvalidOperationException("A selected instrument is no longer registered.")).ToArray();
        return await Prepare(items,cancel);
    }
    public async Task<ScopedEnvironment> Prepare(IEnumerable<DevelopmentTool> tools,CancellationToken cancel,bool addVisualStudio=true)
    {
        var context=new ScopedEnvironment();
        var rows=tools.DistinctBy(t=>t.Key).Where(NeedsExecution).ToList();
        if(rows.Any(r=>!r.ActiveAllowed))throw new InvalidOperationException("Review the selected executable fingerprints before activation.");
        if(rows.GroupBy(t=>t.Id).Any(g=>g.Count()>1))
            throw new InvalidOperationException("Select one version of each tool for this environment.");
        DevelopmentTool? compiler=rows.FirstOrDefault(r=>r.Id=="cl")??
            rows.FirstOrDefault(r=>r.Id is "buildtools" or "vsenv" or "msbuild");
        bool needsMsvc=rows.Any(t=>t.Id is "rustc" or "cargo" or "nvcc" or "cl" or "msbuild" or "buildtools" or "vsenv");
        if(addVisualStudio && needsMsvc)
        {
            compiler??=state.Select("cl");
            if(compiler!=null && compiler.ActiveAllowed && FindRoot(compiler) is {} vs)
                await VisualStudio(vs,compiler,context,cancel);
            else if(rows.Any(t=>t.Id is "cl" or "nvcc" or "msbuild" or "buildtools" or "vsenv"))
                throw new InvalidOperationException("The matching Visual Studio developer environment was not verified. Rescan Visual Studio.");
        }
        // Explicit binary directories go before developer-environment additions.
        var developer=context.Prefix.ToArray();context.Prefix.Clear();
        foreach(var tool in rows)
        {
            cancel.ThrowIfCancellationRequested();
            await DevelopmentIdentity.Recheck(tool,cancel);
            if(!context.Selected.Any(t=>t.Key==tool.Key))context.Selected.Add(tool);
            string bin=Path.GetDirectoryName(ScopedEnvironment.CommandPath(tool))!;
            string parent=Path.GetDirectoryName(bin)??bin;
            if(tool.Id=="dotnet" && Directory.Exists(Path.Combine(bin,"host","fxr")))
            {
                context.Set("DOTNET_ROOT",bin);
                if(tool.Architecture=="x64")context.Set("DOTNET_ROOT_X64",bin);
            }
            if(tool.Id=="go" && File.Exists(Path.Combine(parent,"VERSION")))context.Set("GOROOT",parent);
            if(tool.Id is not ("vsenv" or "buildtools") && (tool.Architecture!="Script" ||
               tool.Path.EndsWith(".bat",StringComparison.OrdinalIgnoreCase) || tool.Path.EndsWith(".cmd",StringComparison.OrdinalIgnoreCase) ||
               tool.Path.EndsWith(".ps1",StringComparison.OrdinalIgnoreCase)))
                context.Directory(bin);
            switch(tool.Definition.Activation)
            {
                case ActivationKind.Java:
                    context.Set("JAVA_HOME",parent);break;
                case ActivationKind.Python:
                    if(tool.Owner==Ownership.CogManaged)
                    {
                        context.Directory(Path.Combine(bin,"Scripts"));
                        context.Unset.UnionWith(["PYTHONHOME","PYTHONPATH","PYTHONUSERBASE"]);
                        context.Set("PYTHONDONTWRITEBYTECODE","1");
                    }
                    if(SafeFile(Path.Combine(parent,"pyvenv.cfg")))
                    {
                        context.Set("VIRTUAL_ENV",parent);context.Unset.UnionWith(["PYTHONHOME","CONDA_PREFIX"]);
                    }
                    else if(SafeDirectory(Path.Combine(bin,"conda-meta")))Conda(bin,context);
                    else context.Unset.UnionWith(["VIRTUAL_ENV","PYTHONHOME","CONDA_PREFIX"]);
                    break;
                case ActivationKind.Conda:
                    Conda(tool.Root,context);break;
                case ActivationKind.Rustup:
                    if(tool.EnvironmentRoot!="")
                    {
                        context.Set("CARGO_HOME",parent);
                        context.Set("RUSTUP_HOME",tool.EnvironmentRoot);
                    }
                    else if(bin.Contains(@"\toolchains\",StringComparison.OrdinalIgnoreCase) &&
                        Path.GetDirectoryName(Path.GetDirectoryName(parent)) is {} rustup)
                    {
                        context.Set("RUSTUP_HOME",rustup);
                        context.Set("RUSTUP_TOOLCHAIN",Path.GetFileName(parent));
                    }
                    context.Set("RUSTUP_AUTO_INSTALL","0");context.Set("RUSTUP_NO_UPDATE_CHECK","1");
                    break;
                case ActivationKind.Cuda:
                    context.Set("CUDA_PATH",parent);
                    context.Directory(Path.Combine(bin,"x64"));
                    break;
                case ActivationKind.Android:
                case ActivationKind.Ndk:
                    if(tool.Sdk!="" && SafeDirectory(tool.Sdk))
                    {
                        context.Set("ANDROID_HOME",tool.Sdk);
                        context.Set("ANDROID_SDK_ROOT",tool.Sdk);
                        context.Directory(Path.Combine(tool.Sdk,"platform-tools"));
                    }
                    if(tool.Id=="ndk")
                    {
                        context.Set("ANDROID_NDK_HOME",tool.Root);
                        context.Set("ANDROID_NDK_ROOT",tool.Root);
                    }
                    break;
                case ActivationKind.Flutter:
                    context.Set("FLUTTER_ROOT",parent);
                    context.Directory(Path.Combine(bin,"cache","dart-sdk","bin"));break;
            }
            if(tool.Id=="dotnet")context.Set("DOTNET_ROOT",bin);
            if(tool.Id=="gradle")context.Set("GRADLE_HOME",parent);
        }
        foreach(string path in developer)context.Directory(path);
        return context;
    }
    static void Conda(string root,ScopedEnvironment context)
    {
        if(!SafeDirectory(Path.Combine(root,"conda-meta")))return;
        context.Set("CONDA_PREFIX",root);context.Unset.UnionWith(["PYTHONHOME","VIRTUAL_ENV"]);
        foreach(string sub in new[]{"","Library\\mingw-w64\\bin","Library\\usr\\bin","Library\\bin","Scripts","bin"})
            context.Directory(Path.Combine(root,sub));
    }
    static string? FindRoot(DevelopmentTool tool)=>DevelopmentDiscovery.FindVsRoot(tool.Path);
    static readonly HashSet<string> DeveloperVariables=new(
    [
        "INCLUDE","LIB","LIBPATH","VCINSTALLDIR","VSINSTALLDIR","VCToolsInstallDir","VCToolsVersion","VisualStudioVersion",
        "WindowsSdkDir","WindowsSDKVersion","WindowsSDKLibVersion","WindowsSdkBinPath","WindowsSdkVerBinPath",
        "UniversalCRTSdkDir","UCRTVersion","VSCMD_ARG_HOST_ARCH","VSCMD_ARG_TGT_ARCH","VSCMD_VER",
        "FrameworkDir","FrameworkDir64","FrameworkVersion","FrameworkVersion64","NETFXSDKDir","ExtensionSdkDir",
        "DevEnvDir","VCToolsRedistDir","WindowsLibPath"
    ],StringComparer.OrdinalIgnoreCase);
    async Task VisualStudio(string root,DevelopmentTool compiler,ScopedEnvironment context,CancellationToken cancel)
    {
        await DevelopmentIdentity.Recheck(compiler,cancel);
        string script=Path.Combine(root,"Common7","Tools","VsDevCmd.bat");
        var env=state.Instruments.FirstOrDefault(r=>r.ActiveAllowed && Discovery.Paths.Equals(script,r.Path));
        bool systemLocation=new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86}
            .Any(s=>root.StartsWith(Environment.GetFolderPath(s)+"\\",StringComparison.OrdinalIgnoreCase));
        if(!SafeFile(script) || script.IndexOfAny(['%','"','\r','\n'])>=0 || env==null && !systemLocation)
            throw new InvalidOperationException("Review the Visual Studio developer script for this installation.");
        if(env!=null){await DevelopmentIdentity.Recheck(env,cancel);context.Selected.Add(env);}
        if(!context.Selected.Any(t=>t.Key==compiler.Key))context.Selected.Add(compiler);
        string arch=compiler.Id=="cl"?Path.GetFileName(Path.GetDirectoryName(compiler.Path))!:Tools.Platform;
        if(arch is not ("x64" or "x86" or "arm64" or "arm64ec"))throw new InvalidOperationException("Unsupported compiler target.");
        var psi=Processes.StartInfo(Processes.CommandPrompt);
        psi.WorkingDirectory=Environment.SystemDirectory;
        psi.StandardOutputEncoding=Encoding.Unicode;
        psi.StandardErrorEncoding=Encoding.Unicode;
        Minimal(psi);
        psi.Environment["COG_VSDEV"]=script;
        psi.Environment["VSCMD_SKIP_SENDTELEMETRY"]="1";
        // Only a constant command and allowlisted architecture reach cmd. Capture an allowlist
        // from a fresh developer process. Do not retain or export the rest of its environment.
        psi.Arguments="/d /u /v:off /s /c \"call \"%COG_VSDEV%\" -no_logo -arch="+arch+" -host_arch="+Tools.Platform+" >nul && set\"";
        var result=await Processes.Run(psi,40,cancel,131072,false);
        cancel.ThrowIfCancellationRequested();
        if(result.ExitCode!=0)throw new InvalidOperationException("Visual Studio could not initialize the selected developer environment.");
        foreach(var line in result.Output.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries))
        {
            int i=line.IndexOf('=');
            if(i<1)continue;
            string key=line[..i],value=line[(i+1)..];
            if(DeveloperVariables.Contains(key))context.Set(key,value);
            if(key.Equals("PATH",StringComparison.OrdinalIgnoreCase))
                foreach(string folder in value.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
                    context.Directory(folder);
        }
        if(!context.Values.ContainsKey("LIB") || !context.Values.ContainsKey("INCLUDE"))
            throw new InvalidOperationException("The Visual Studio C++ headers or libraries are not available in this setup.");
    }
    internal static void Minimal(ProcessStartInfo psi)
    {
        string[] retained=["SystemRoot","windir","SystemDrive","ComSpec","ProgramFiles","ProgramFiles(x86)","ProgramW6432",
            "ProgramData","CommonProgramFiles","CommonProgramFiles(x86)","CommonProgramW6432","ALLUSERSPROFILE","OS",
            "PROCESSOR_ARCHITECTURE","PROCESSOR_IDENTIFIER","PROCESSOR_LEVEL","NUMBER_OF_PROCESSORS","TEMP","TMP","USERNAME",
            "USERPROFILE","HOMEDRIVE","HOMEPATH","LOCALAPPDATA","APPDATA","PUBLIC","PATHEXT"];
        foreach(string key in psi.Environment.Keys.ToArray())
            if(!retained.Contains(key,Discovery.Paths) && !Regex.IsMatch(key,@"^COG_ARG_\d+$"))psi.Environment.Remove(key);
        psi.Environment["ComSpec"]=Processes.CommandPrompt;
        psi.Environment["PATH"]=string.Join(';',Environment.SystemDirectory,Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Path.GetDirectoryName(Processes.WindowsPowerShell),Path.Combine(Environment.SystemDirectory,"Wbem"));
        psi.Environment["NoDefaultCurrentDirectoryInExePath"]="1";
    }
}
