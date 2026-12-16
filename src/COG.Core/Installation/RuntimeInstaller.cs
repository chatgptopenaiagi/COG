using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cog;

public static class RuntimeInstaller
{
    internal static string Node(InstallIndex index)=>index.Executable(ToolId.Node)??Discovery.NodePath()??
        throw new InvalidOperationException("Node.js is missing. Run Repair.");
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
        string cli=NpmCli(index.Executable(ToolId.Npm)??Discovery.NpmPath())??
            throw new InvalidOperationException("A working npm command-line package is required. Repair npm.");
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
                        ToolId.Ninja=>Unique(stage,"ninja.exe"),ToolId.CMake=>Unique(stage,"cmake.exe"),
                        ToolId.Flutter=>Unique(stage,"flutter.bat",@"\bin\flutter.bat"),
                        ToolId.Kotlin=>Unique(stage,"kotlinc.bat"),
                        _=>throw new NotSupportedException("No verified private launcher is available for this package.")
                    };
                    if(release.Id==ToolId.Node)WindowsTrust.Verify(executable,"OpenJS Foundation");
                    if(release.Id==ToolId.PowerShell)WindowsTrust.Verify(executable,"Microsoft Corporation");
                    break;
            }
            if(!File.Exists(executable))throw new InvalidDataException("The declared launcher is missing from this package.");
            if(executable.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))CheckMachine(executable);
            return Path.GetRelativePath(stage,executable);
        }
        finally{foreach(var h in handles)h.Dispose();}
    }

    public static async Task<string[]> Verify(ToolId id,string path,string version,InstallIndex index,
        string? codexPath,CancellationToken cancel)
    {
        using var probe=new ProbeEnvironment();
        if(id==ToolId.Codex)
        {
            var settings=new Settings{CodexHome=probe.Home,WorkingDirectory=probe.Home,CodexPath=path};
            var candidate=Discovery.Classify(path,"COG managed")??throw new InvalidDataException("Unrecognized CLI launcher.");
            var result=await Discovery.Verify(candidate,settings,cancel);
            if(!result.Install.Eligible || result.Install.Version!=version)throw new InvalidDataException("Codex version or help did not match the selected release.");
            var caps=await new CapabilityEngine(probe.Home).Inspect(settings,result.Install,result.Help,true,cancel);
            return ["--version","--help",..caps.Interfaces];
        }
        if(id==ToolId.Acp)
        {
            var result=await AcpProtocol.Test(new(path,Node(index),codexPath),cancel);
            if(result.Version!=version)throw new InvalidDataException("Unexpected ACP version during initialization.");
            return ["ACP "+result.Protocol,..result.Capabilities];
        }
        async Task<string> Run(string file,params string[] args)
        {
            var info=Processes.Tool(file,args);
            ProbeEnvironment.Isolate(info,probe.Home);info.WorkingDirectory=probe.Home;
            if(id==ToolId.Npm)ProbeEnvironment.Prepend(info,Path.GetDirectoryName(Node(index))!);
            if(id is ToolId.Gradle or ToolId.Kotlin)
            {
                if(index.Executable(ToolId.Java) is {} java)info.Environment["JAVA_HOME"]=Path.GetDirectoryName(Path.GetDirectoryName(java)!);
                info.Environment["GRADLE_USER_HOME"]=Path.Combine(probe.Home,"gradle");
            }
            if(id==ToolId.Flutter)
            {
                if(index.Executable(ToolId.Git) is {} git)ProbeEnvironment.Prepend(info,Path.GetDirectoryName(git)!);
                info.Environment["CI"]="true";info.Environment["FLUTTER_SUPPRESS_ANALYTICS"]="true";
            }
            var output=await Processes.Run(info,id==ToolId.Flutter?180:35,cancel);
            cancel.ThrowIfCancellationRequested();
            if(output.ExitCode!=0)throw new InstallFailure(id.Label()+" did not pass runtime verification.",output.ExitCode);
            return output.Output;
        }
        string text=id switch
        {
            ToolId.Java or ToolId.Kotlin=>await Run(path,"-version"),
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
