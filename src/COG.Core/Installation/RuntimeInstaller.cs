using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cog;

public static class RuntimeInstaller
{
    internal static async Task<Dictionary<string,string>> Companions(ToolId id,string root,string launcher,CancellationToken cancel)
    {
        string bin=Path.GetDirectoryName(launcher)!;
        var matches=new Dictionary<string,string>(Discovery.Paths);
        string[] names=id switch
        {
            ToolId.Node or ToolId.Npm=>["npm.cmd","npx.cmd",@"node_modules\npm\bin\npm-cli.js",@"node_modules\npm\bin\npx-cli.js"],
            ToolId.Java=>["javac.exe","jar.exe","keytool.exe"],
            ToolId.Rust=>["rustdoc.exe","cargo.exe","rustfmt.exe","cargo-fmt.exe","cargo-clippy.exe","clippy-driver.exe"],
            ToolId.Python=>[@"Scripts\pip.exe",@"Scripts\pip3.exe"],
            ToolId.Flutter=>["dart.bat",@"cache\dart-sdk\bin\dart.exe"],
            ToolId.Git=>["git-gui.exe"],_=>[]
        };
        foreach(string name in names)
        {
            string path=InstallFiles.Child(bin,name);
            if(!Discovery.Paths.Equals(path,launcher) && DevelopmentSources.SafeFile(path))
                matches[Path.GetRelativePath(root,path)]=await InstallFiles.Hash(path,cancel);
        }
        return matches;
    }
    internal static string Dependency(InstallIndex index,ToolId id)
    {
        var path=index.Executable(id)??LauncherIdentity.Known(id);
        if(path==null || !LauncherIdentity.CanProbe(id,path,index))
            throw new InvalidOperationException(id.Label()+" is missing or changed. Review it in Installation Center before using it.");
        return path;
    }
    internal static string Node(InstallIndex index)=>Dependency(index,ToolId.Node);
    public static string? NpmCli(string? launcher)
    {
        if(!Discovery.ValidFile(launcher))return null;
        string folder=Path.GetDirectoryName(launcher)!;
        string file=Path.Combine(folder,"node_modules","npm","bin","npm-cli.js");
        if(File.Exists(file))return file;
        return null;
    }
    static string Unique(string root,string name,string? suffix=null)
    {
        string[] candidates=InstallFiles.Contents(root).Where(p=>Discovery.Paths.Equals(Path.GetFileName(p),name) &&
            (suffix==null || p.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))).Take(2).ToArray();
        if(candidates.Length!=1)throw new InvalidDataException("A unique "+name+" entry was not found. The package layout may have changed.");
        return candidates[0];
    }
    static void CheckMachine(string program)
    {
        using var file=File.OpenRead(program);
        using var reader=new PEReader(file);
        if(reader.PEHeaders.CoffHeader.Machine!=Machine.Amd64 && reader.PEHeaders.CorHeader==null)
            throw new InvalidDataException("The selected program does not match the x64 runtime.");
    }
    static async Task NpmCi(string stage,PackageRelease release,string[] archives,InstallIndex index,bool share,CancellationToken cancel)
    {
        string node=Node(index);
        string cli=NpmCli(Dependency(index,ToolId.Npm))??
            throw new InvalidOperationException("A working npm command-line package is required. Repair npm.");
        if(index.Selected(ToolId.Npm)!=null || index.Selected(ToolId.Node)!=null && !index.External.ContainsKey(ToolId.Npm))
            if(!LauncherIdentity.Matches(index,ToolId.Npm,cli))
                throw new InvalidDataException("The private npm program changed. Repair npm or Node.js first.");
        var doc=JsonNode.Parse(release.LockJson!)!;
        var table=doc["packages"]!.AsObject();
        // npm consumes only pre-verified tarballs. Its resolver is offline and scripts are disabled.
        for(int i=0;i<archives.Length;i++)
        {
            await InstallFiles.Extract(archives[i],stage,PackageFormat.NpmTree,cancel,validateOnly:true);
            var entry=table[release.Files[i].NpmLocation!]!;
            entry["resolved"]=new Uri(Path.GetFullPath(archives[i])).AbsoluteUri;
        }
        InstallFiles.DirectorySafe(stage);
        var manifest=table[""]!.DeepClone();manifest["private"]=true;
        await File.WriteAllTextAsync(Path.Combine(stage,"package.json"),manifest.ToJsonString(),cancel);
        await File.WriteAllTextAsync(Path.Combine(stage,"package-lock.json"),doc.ToJsonString(),cancel);
        using var sandbox=new ProbeEnvironment();
        var info=Processes.StartInfo(node,cli,"ci","--offline","--ignore-scripts","--no-audit","--no-fund",
            "--no-progress","--no-update-notifier","--engine-strict","--registry=https://registry.npmjs.org/");
        if(share)info.ArgumentList.Add("--omit=optional");
        info.WorkingDirectory=stage;
        ProbeEnvironment.Isolate(info,sandbox.Home);
        ProbeEnvironment.Prepend(info,Path.GetDirectoryName(node)!);
        var result=await Processes.Run(info,240,cancel);
        cancel.ThrowIfCancellationRequested();
        if(result.ExitCode!=0)
        {
            string code=Regex.Match(result.Output,@"(?im)npm (?:error|ERR!) code ([A-Z0-9_]{2,32})\b").Groups[1].Value;
            if(Regex.IsMatch(result.Output,@"(?i)Missing: @openai/codex-"))code+=" (incomplete npm platform lock)";
            throw new InstallFailure("Private npm setup failed "+code+". Verify the selected Node.js and npm versions.",result.ExitCode);
        }
        // Keep the portable upstream lock, free of temporary paths.
        await File.WriteAllTextAsync(Path.Combine(stage,"package-lock.json"),release.LockJson!,cancel);
        var hidden=Path.Combine(stage,"node_modules",".package-lock.json");
        if(File.Exists(hidden))File.Delete(hidden);
        foreach(var file in release.Files)
        {
            string meta=InstallFiles.Child(stage,file.NpmLocation!+"/package.json");
            var installed=JsonSerializer.Deserialize<JsonElement>(await File.ReadAllBytesAsync(meta,cancel));
            if(installed.GetProperty("version").GetString()!=table[file.NpmLocation!]!["version"]!.GetValue<string>() ||
                file.Name!=installed.GetProperty("name").GetString()+" "+installed.GetProperty("version").GetString())
                throw new InvalidDataException("An installed npm dependency differs from the accepted lock.");
        }
        if(!share)
        {
            string native=Unique(InstallFiles.Child(stage,ReleaseCatalog.NativeModule),"codex.exe");
            CheckMachine(native);WindowsTrust.Verify(native,"OpenAI OpCo, LLC","OpenAI, LLC","OpenAI");
        }
    }
    public static async Task<string> Stage(PackageRelease release,string[] archives,string stage,InstallIndex index,
        bool share,CancellationToken cancel)
    {
        if(archives.Length==0 || archives.Length!=release.Files.Length)throw new InvalidDataException("The download set is incomplete.");
        var handles=new List<FileStream>();
        try
        {
            for(int i=0;i<archives.Length;i++)
            {
                handles.Add(File.OpenRead(archives[i])); // deny replacement through extraction and npm ci
                await PackageTransport.Verify(archives[i],release.Files[i],cancel);
            }
            if(release.Format==PackageFormat.NpmTree)await NpmCi(stage,release,archives,index,share,cancel);
            else if(release.Format==PackageFormat.RustComponents && release.Id==ToolId.Rust)
                await RustManifests.Stage(stage,release,archives,cancel);
            else if(release.Format==PackageFormat.Executable && release.Id==ToolId.Android)
            {
                if(Directory.Exists(stage) || File.Exists(stage))throw new IOException("Staging directory already exists.");
                InstallFiles.DirectorySafe(stage);
                File.Copy(archives.Single(),Path.Combine(stage,"android.exe"),false);
            }
            else await InstallFiles.Extract(archives.Single(),stage,release.Format,cancel);
            string executable;
            switch(release.Id)
            {
                case ToolId.Codex when release.Format!=PackageFormat.NpmTree:
                    string manifest=Unique(stage,"codex-package.json");
                    var package=JsonSerializer.Deserialize<JsonElement>(await File.ReadAllBytesAsync(manifest,cancel));
                    if(package.GetProperty("variant").GetString()!="codex" || package.GetProperty("version").GetString()!=release.Version ||
                        package.GetProperty("target").GetString()!="x86_64-pc-windows-msvc")
                        throw new InvalidDataException("Incorrect Codex release or platform.");
                    executable=InstallFiles.Child(Path.GetDirectoryName(manifest)!,package.GetProperty("entrypoint").GetString()!);
                    if(!Discovery.Paths.Equals(Path.GetFileName(executable),"codex.exe"))throw new InvalidDataException("Unexpected Codex launcher.");
                    WindowsTrust.Verify(executable,"OpenAI OpCo, LLC","OpenAI, LLC","OpenAI");
                    break;
                case ToolId.Codex:
                case ToolId.Acp:
                    string module=InstallFiles.Child(stage,"node_modules/"+release.PackageId);
                    var metadata=JsonSerializer.Deserialize<JsonElement>(await File.ReadAllBytesAsync(Path.Combine(module,"package.json"),cancel));
                    executable=InstallFiles.Child(module,metadata.GetProperty("bin").GetProperty(release.Id==ToolId.Codex?"codex":"codex-acp").GetString()!);
                    break;
                case ToolId.Npm:
                    string dest=Path.Combine(stage,"node_modules","npm");
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    Directory.Move(Path.Combine(stage,"package"),dest);
                    foreach(var name in new[]{"npm.cmd","npx.cmd"})File.Copy(Path.Combine(dest,"bin",name),Path.Combine(stage,name));
                    executable=Path.Combine(stage,"npm.cmd");
                    break;
                default:
                    executable=release.Id switch
                    {
                        ToolId.Node=>Unique(stage,"node.exe"),ToolId.PowerShell=>Unique(stage,"pwsh.exe"),
                        ToolId.Git=>Unique(stage,"git.exe",@"\cmd\git.exe"),ToolId.GitHub=>Unique(stage,"gh.exe"),
                        ToolId.Gradle=>Unique(stage,"gradle.bat"),ToolId.Java=>Unique(stage,"java.exe",@"\bin\java.exe"),
                        ToolId.Python=>InstallFiles.Child(stage,"python.exe"),ToolId.DotNet=>InstallFiles.Child(stage,"dotnet.exe"),
                        ToolId.Go=>InstallFiles.Child(stage,@"go\bin\go.exe"),ToolId.Sqlite=>Unique(stage,"sqlite3.exe"),
                        ToolId.Ninja=>Unique(stage,"ninja.exe"),ToolId.CMake=>Unique(stage,"cmake.exe"),
                        ToolId.Flutter=>Unique(stage,"flutter.bat",@"\bin\flutter.bat"),
                        ToolId.Android=>InstallFiles.Child(stage,"android.exe"),
                        ToolId.Rust=>InstallFiles.Child(stage,@"bin\rustc.exe"),
                        ToolId.Dart=>InstallFiles.Child(stage,@"dart-sdk\bin\dart.exe"),
                        ToolId.Kotlin=>Unique(stage,"kotlinc.bat"),
                        _=>throw new NotSupportedException("No verified private launcher is available for this package.")
                    };
                    if(release.Id==ToolId.Node)WindowsTrust.Verify(executable,"OpenJS Foundation");
                    if(release.Id==ToolId.PowerShell)WindowsTrust.Verify(executable,"Microsoft Corporation");
                    if(release.Id is ToolId.Java or ToolId.Git or ToolId.GitHub or ToolId.CMake or ToolId.Python or ToolId.DotNet or ToolId.Android &&
                        !DevelopmentIdentity.Signed(LauncherIdentity.Provider(release.Id),executable))
                        throw new InvalidDataException("This tool's signed publisher could not be verified. No program was started.");
                    break;
            }
            if(!File.Exists(executable))throw new InvalidDataException("The declared launcher is missing from this package.");
            if(executable.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))CheckMachine(executable);
            return Path.GetRelativePath(stage,executable);
        }
        finally{foreach(var h in handles)h.Dispose();}
    }

    // Generate pip launchers only in a freshly extracted Python distribution.
    // They record the absolute interpreter, so do this after the directory move.
    public static async Task ConfigurePython(string executable,CancellationToken cancel)
    {
        using var sandbox=new ProbeEnvironment();
        string folder=Path.GetDirectoryName(executable)!;
        if(File.Exists(Path.Combine(folder,"Scripts","pip.exe")))return;
        // The Windows install-manager archive may already contain the module
        // without any console scripts. ensurepip leaves that case unchanged.
        // Generate scripts from its own verified, offline wheel in this fresh
        // package only. Never run this step against an existing interpreter.
        bool bundled=File.Exists(Path.Combine(folder,"Lib","site-packages","pip","__init__.py"));
        string wheels=Path.Combine(folder,"Lib","ensurepip","_bundled");
        string[] files=Directory.Exists(wheels)?Directory.GetFiles(wheels,"pip-*.whl"):[];
        if(files.Length!=1)throw new InvalidDataException("A single verified pip wheel is required in the Python archive.");
        var info=bundled?Processes.StartInfo(executable,"-I","-B","-m","pip","--isolated","--disable-pip-version-check",
            "install","--no-index","--no-deps","--no-cache-dir","--force-reinstall","--no-compile",files[0]):
            Processes.StartInfo(executable,"-I","-B","-m","ensurepip","--default-pip");
        ToolActivation.Minimal(info);
        info.WorkingDirectory=sandbox.Home;
        info.Environment["TEMP"]=info.Environment["TMP"]=sandbox.Home;
        info.Environment["PIP_CONFIG_FILE"]="NUL";
        info.Environment["PIP_NO_INDEX"]="1";
        var result=await Processes.Run(info,160,cancel);
        cancel.ThrowIfCancellationRequested();
        if(result.ExitCode!=0)throw new InstallFailure("The bundled Python installer could not prepare pip offline. Choose a writable local folder.",result.ExitCode);
    }

    public static async Task<string[]> Verify(ToolId id,string path,string version,InstallIndex index,
        string? codexPath,CancellationToken cancel,Action<string>? retrying=null,string? requiredCodexRange=null)
    {
        using var probe=new ProbeEnvironment();
        if(id==ToolId.Codex)
        {
            var settings=new Settings{CodexHome=probe.Home,WorkingDirectory=probe.Home,CodexPath=path};
            if(Path.GetExtension(path).ToLowerInvariant() is ".js" or ".cjs" or ".mjs")settings.LauncherNode=Node(index);
            var candidate=Discovery.Classify(path,"COG managed")??throw new InvalidDataException("Unrecognized CLI launcher.");
            var result=await Discovery.Verify(candidate,settings,cancel,firstRun:true,retrying:retrying);
            if(!result.Install.Eligible)throw new InvalidDataException("Codex validation failed. "+result.Install.Detail+". Check Windows application control and retry.");
            if(result.Install.Version!=version)throw new InvalidDataException("Codex version or help did not match the selected release.");
            var caps=await new CapabilityEngine(probe.Home).Inspect(settings,result.Install,result.Help,true,cancel);
            return ["--version","--help",..caps.Interfaces];
        }
        if(id==ToolId.Acp)
        {
            var result=await AcpProtocol.Test(new(path,Node(index),codexPath),cancel,index:index,requiredCodexRange:requiredCodexRange);
            if(result.Version!=version)throw new InvalidDataException("Unexpected ACP version during initialization.");
            return ["ACP "+result.Protocol,..result.Capabilities];
        }
        async Task<string> Run(string file,params string[] args)
        {
            var info=Processes.Tool(file,args);
            ToolActivation.Minimal(info);
            ProbeEnvironment.Isolate(info,probe.Home);info.WorkingDirectory=probe.Home;
            if(id==ToolId.Android)AndroidTools.Isolate(info,probe.Home);
            if(id==ToolId.Dart)info.Environment["DART_SUPPRESS_ANALYTICS"]="true";
            if(id==ToolId.Rust)
            {
                info.Environment["CARGO_HOME"]=Path.Combine(probe.Home,"cargo");
                info.Environment["CARGO_NET_OFFLINE"]="true";
                ProbeEnvironment.Prepend(info,Path.GetDirectoryName(path)!);
            }
            if(id==ToolId.Go)
            {
                info.Environment["GOTOOLCHAIN"]="local";info.Environment["GOENV"]="off";
                info.Environment["GOPROXY"]="off";info.Environment["GOTELEMETRY"]="off";
                info.Environment["GOPATH"]=Path.Combine(probe.Home,"go");
            }
            if(id==ToolId.Python)
            {
                info.Environment["PIP_CONFIG_FILE"]="NUL";info.Environment["PIP_NO_INDEX"]="1";
                info.Environment["PIP_DISABLE_PIP_VERSION_CHECK"]="1";info.Environment["PYTHONDONTWRITEBYTECODE"]="1";
            }
            if(id==ToolId.DotNet)
            {
                info.Environment["DOTNET_CLI_HOME"]=probe.Home;info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"]="1";
                info.Environment["DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE"]="true";info.Environment["DOTNET_NOLOGO"]="1";
                info.Environment["DOTNET_GENERATE_ASPNET_CERTIFICATE"]="false";
                info.Environment["DOTNET_ROOT"]=Path.GetDirectoryName(file);
            }
            if(id is ToolId.Java or ToolId.Kotlin or ToolId.Gradle)JvmPath.Isolate(info);
            if(id==ToolId.Npm)ProbeEnvironment.Prepend(info,Path.GetDirectoryName(Node(index))!);
            if(id is ToolId.Gradle or ToolId.Kotlin)
            {
                var java=Dependency(index,ToolId.Java);
                if(JvmPath.UnsafeForBatch(java)||JvmPath.UnsafeForBatch(file))
                    throw new InvalidOperationException(JvmPath.LocationHelp);
                info.Environment["JAVA_HOME"]=JvmPath.Home(java);
                ProbeEnvironment.Prepend(info,Path.GetDirectoryName(java)!);
                info.Environment["GRADLE_USER_HOME"]=Path.Combine(probe.Home,"gradle");
            }
            if(id==ToolId.Flutter)
            {
                ProbeEnvironment.Prepend(info,Path.GetDirectoryName(Dependency(index,ToolId.Git))!);
                info.Environment["CI"]="true";info.Environment["FLUTTER_SUPPRESS_ANALYTICS"]="true";
                info.Environment["FLUTTER_NO_UPDATE_CHECK"]="true";info.Environment["DART_SUPPRESS_ANALYTICS"]="true";
                info.Environment["GIT_CONFIG_GLOBAL"]="NUL";info.Environment["GIT_CONFIG_NOSYSTEM"]="1";
                info.Environment["GIT_TERMINAL_PROMPT"]="0";
                info.Environment["USERPROFILE"]=probe.Home;info.Environment["HOME"]=probe.Home;
                info.Environment["PUB_CACHE"]=Path.Combine(probe.Home,"pub-cache");
                info.Environment["LOCALAPPDATA"]=Path.Combine(probe.Home,"local");
                info.Environment["APPDATA"]=Path.Combine(probe.Home,"roaming");
            }
            var output=await Processes.Run(info,id switch {ToolId.Flutter=>180,ToolId.Android=>90,_=>35},cancel);
            cancel.ThrowIfCancellationRequested();
            if(id==ToolId.Android && output.ExitCode!=0 && output.Output.Contains("ANSI code page",StringComparison.OrdinalIgnoreCase))
                throw new InstallFailure("The Android CLI cannot read this path on your Windows code page. Choose a short installation location with basic Latin letters and retry.",output.ExitCode);
            if(id==ToolId.Java && output.ExitCode!=0 && output.Output.Contains("could not find java.dll",StringComparison.OrdinalIgnoreCase))
                throw new InstallFailure("This Java launcher cannot load java.dll. Choose a short installation folder using basic Latin letters, then retry.",output.ExitCode);
            if(id is ToolId.Gradle or ToolId.Kotlin && output.ExitCode!=0 &&
                (file.Any(c=>c>127) || index.Executable(ToolId.Java)?.Any(c=>c>127)==true))
                throw new InstallFailure("The JVM could not start this tool. "+JvmPath.LocationHelp,output.ExitCode);
            if(output.ExitCode!=0)throw new InstallFailure(id.Label()+" did not pass runtime verification.",output.ExitCode);
            return output.Output;
        }
        string text=id switch
        {
            ToolId.Java or ToolId.Kotlin=>await Run(path,"-version"),
            ToolId.Go=>await Run(path,"version"),
            ToolId.Android=>await Run(path,"--no-metrics","--version"),
            ToolId.Python=>await Run(path,"-I","-B","--version"),
            ToolId.Flutter=>await Run(path,"--no-version-check","--version","--machine"),
            ToolId.PowerShell=>await Run(path,"-NoLogo","-NoProfile","-NonInteractive","-Command","$PSVersionTable.PSVersion.ToString()"),
            _=>await Run(path,"--version")
        };
        var detected=Regex.Match(text,@"(?<!\d)\d+\.\d+(?:\.\d+){0,3}(?:[-+][\w.-]+)?").Value;
        bool matches=id switch
        {
            ToolId.Git=>text.Contains(version[..version.LastIndexOf('.')] + ".windows."+version.Split('.').Last(),StringComparison.OrdinalIgnoreCase) ||
                text.Contains("git version "+version+".windows.",StringComparison.OrdinalIgnoreCase),
            ToolId.Java=>text.Contains(version,StringComparison.Ordinal),
            ToolId.Flutter=>text.Contains('"'+version+'"',StringComparison.Ordinal),
            _=>detected==version
        };
        if(!matches)throw new InvalidDataException(id.Label()+" did not report the expected release.");
        if(id==ToolId.Rust)
        {
            string bin=Path.GetDirectoryName(path)!;
            string cargo=await Run(Path.Combine(bin,"cargo.exe"),"--version");
            if(!cargo.StartsWith("cargo "+version+" ",StringComparison.Ordinal) ||
                !(await Run(path,"-vV")).Contains("host: "+RustManifests.Target,StringComparison.Ordinal) ||
                !(await Run(Path.Combine(bin,"rustfmt.exe"),"--version")).StartsWith("rustfmt ",StringComparison.Ordinal) ||
                !(await Run(Path.Combine(bin,"cargo.exe"),"clippy","--version")).StartsWith("clippy ",StringComparison.Ordinal))
                throw new InvalidDataException("Rust toolchain verification did not match the selected components.");
            // Prove compiler and host standard library compatibility without a linker or a user project.
            await File.WriteAllTextAsync(Path.Combine(probe.Home,"lib.rs"),"pub fn answer() -> i32 { 6 * 7 }",cancel);
            await Run(path,"--crate-type=lib","lib.rs","-o","check.rlib");
            if(new FileInfo(Path.Combine(probe.Home,"check.rlib")).Length==0)
                throw new InvalidDataException("Rust did not create its test library.");
            return ["rustc","cargo","clippy","rustfmt","library compilation",RustManifests.Target];
        }
        if(id==ToolId.Android)
        {
            var help=await Run(path,"--no-metrics","sdk","install","--help");
            if(!AndroidTools.SupportsInstall(help))
                throw new InvalidDataException("The selected Android CLI lacks the verified SDK installation options.");
            return ["--version","--sdk","sdk install","--no-downgrade","--ignore-outdated-xmls"];
        }
        if(id==ToolId.Python)
        {
            string pip=Path.Combine(Path.GetDirectoryName(path)!,"Scripts","pip.exe");
            if(!File.Exists(pip))throw new InvalidDataException("The private Python installation did not supply a pip launcher.");
            string module=await Run(path,"-I","-B","-m","pip","--version");
            var value=Regex.Match(module,@"(?m)^pip (\d+\.\d+(?:\.\d+)?) ");
            if(!value.Success || !(await Run(pip,"--version")).Contains(value.Value))
                throw new InvalidDataException("A verified pip launcher for this Python was not found.");
            return ["python --version","pip "+value.Groups[1].Value];
        }
        if(id==ToolId.Sqlite)
        {
            if(!(await Run(path,"-batch","-init","NUL",":memory:","SELECT 6 * 7;")).Trim().Equals("42"))
                throw new InvalidDataException("An isolated SQLite query did not produce the expected value.");
            return ["sqlite3 --version","in-memory SQL"];
        }
        if(id==ToolId.Java)
        {
            string compiler=Path.Combine(Path.GetDirectoryName(path)!,"javac.exe");
            if(!DevelopmentIdentity.Signed("javac",compiler))
                throw new InvalidDataException("A verified Java compiler is required for a JDK installation.");
            await File.WriteAllTextAsync(Path.Combine(probe.Home,"CogProbe.java"),
                "public final class CogProbe { public static void main(String[] args) { System.out.println(\"COG_JAVA_\"+(6*7)); } }",cancel);
            try
            {
                await Run(compiler,"-encoding","UTF-8","-proc:none","CogProbe.java");
                string answer=await Run(path,"-cp",".","CogProbe");
                if(!File.Exists(Path.Combine(probe.Home,"CogProbe.class")) || !answer.Contains("COG_JAVA_42",StringComparison.Ordinal))
                    throw new InvalidDataException("The selected Java runtime did not return the expected result.");
            }
            catch(InstallFailure ex)
            {
                throw new InstallFailure("The JDK could not compile and run a test class. "+JvmPath.LocationHelp,ex.ExitCode);
            }
            return ["runtime version","javac","local compile and run"];
        }
        if(id is ToolId.Node or ToolId.Npm)
        {
            string dir=Path.GetDirectoryName(path)!;
            var npm=await Run(Path.Combine(dir,"npm.cmd"),"--version");
            var npx=await Run(Path.Combine(dir,"npx.cmd"),"--version");
            if(!Regex.IsMatch(npm.Trim(),@"^\d+\.\d+\.\d+[\w.-]*$") || npx.Trim()!=npm.Trim())
                throw new InvalidDataException("The npm or npx launchers did not verify.");
            return ["--version","npm "+npm.Trim(),"npx "+npx.Trim()];
        }
        return ["runtime version"];
    }
}
public sealed class InstallFailure(string message,int code):Exception(message)
{
    public int ExitCode {get;}=code;
}
