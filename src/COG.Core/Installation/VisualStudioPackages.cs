using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Cog.DevelopmentSources;

namespace Cog;

public sealed partial class ReleaseCatalog
{
    // Match the publisher's stable channel to Microsoft's package manifest.
    // The channel's generic vs_Setup.exe is not the Build Tools bootstrapper.
    async Task<PackageRelease> BuildTools(string requested,CancellationToken cancel)
    {
        const string channel="https://aka.ms/vs/stable/channel";
        var metadata=await transport.Json(channel,cancel);
        string version=Tools.Version(Value(metadata.GetProperty("info"),"productDisplayVersion"));
        if(requested!="" && requested!=version)throw new NotSupportedException("Only the current stable Build Tools workload is offered. Use Visual Studio Installer for other channels.");
        var product=metadata.GetProperty("channelItems").EnumerateArray().SingleOrDefault(e=>
            Value(e,"id")=="Microsoft.VisualStudio.Product.BuildTools" && Value(e,"type")=="ChannelProduct");
        if(product.ValueKind!=JsonValueKind.Object || FeatureLine(Value(product,"version"))!=FeatureLine(version))
            throw new InvalidDataException("Visual Studio channel and Build Tools versions disagree.");
        string id=ToolId.BuildTools.PackageId()!;
        string yaml=await transport.Text("https://raw.githubusercontent.com/microsoft/winget-pkgs/master/manifests/m/Microsoft/VisualStudio/BuildTools/"+
            version+"/"+id+".installer.yaml",cancel,1_048_576);
        string Field(string name)
        {
            var fields=Regex.Matches(yaml,@"(?m)^[ \t-]*"+name+@":[ \t]+([^ \t\r\n#]+)[ \t]*(?:#.*)?\r?$",RegexOptions.NonBacktracking);
            return fields.Count==1?fields[0].Groups[1].Value:throw new InvalidDataException("The Microsoft installer manifest layout has changed.");
        }
        string url=Field("InstallerUrl"),sha=Field("InstallerSha256").ToLowerInvariant();
        if(Field("PackageIdentifier")!=id || Field("PackageVersion")!=version || Field("Architecture")!="x64" || Field("InstallerType")!="exe" ||
            !Regex.IsMatch(url,@"\Ahttps://download\.visualstudio\.microsoft\.com/download/pr/[a-f0-9-]{36}/[a-f0-9]{64}/vs_BuildTools\.exe\z",RegexOptions.IgnoreCase) ||
            !url.Contains("/"+sha+"/",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected Microsoft Visual Studio Build Tools package.");
        var uri=new Uri(url);
        return new(ToolId.BuildTools,version,"Microsoft Visual Studio Installer",id,PackageFormat.BuildTools,
            [new("vs_BuildTools.exe",uri,PackageTransport.Digest("sha256:"+sha),await transport.Length(uri,cancel),
                "Microsoft package SHA-256 and Authenticode")],"https://learn.microsoft.com/visualstudio/releases/2026/release-history");
    }
}

public sealed record StudioInstance(string Root,string Product,string Version,bool Preview,bool Ready)
{
    public string Build=>Path.Combine(Root,"MSBuild","Current","Bin","MSBuild.exe");
}
public static class VisualStudioPackages
{
    public const string Workload="Microsoft.VisualStudio.Workload.VCTools";
    static string Installer=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Microsoft Visual Studio","Installer");

    public static async Task<StudioInstance[]> Instances(CancellationToken cancel)
    {
        if(LocalData.PrivateTools)return [];
        string locator=Path.Combine(Installer,"vswhere.exe");
        if(!File.Exists(locator))return [];
        if(!SafeFile(locator) || !DevelopmentIdentity.Signed("vswhere",locator) ||
            !Discovery.Paths.Equals(FileVersionInfo.GetVersionInfo(locator).OriginalFilename,"vswhere.exe"))
            throw new InvalidOperationException("Verify the Visual Studio Installer before checking its instances.");
        var info=Processes.StartInfo(locator,"-all","-products","*","-prerelease","-format","json","-utf8","-nologo");
        ToolActivation.Minimal(info);
        info.StandardOutputEncoding=Encoding.UTF8;info.WorkingDirectory=Environment.SystemDirectory;
        var response=await Processes.Run(info,15,cancel,1_048_576);
        cancel.ThrowIfCancellationRequested();
        if(response.ExitCode!=0)throw new InvalidOperationException("Visual Studio Installer did not respond. Refresh before installing.");
        using var doc=JsonDocument.Parse(response.StandardOutput);
        var instances=new List<StudioInstance>();
        foreach(var item in doc.RootElement.EnumerateArray())
        {
            string Text(string name)=>item.TryGetProperty(name,out var field)?field.GetString()??"":"";
            bool Flag(string name)=>item.TryGetProperty(name,out var field) && field.ValueKind==JsonValueKind.True;
            string root=Text("installationPath"),id=Text("productId");
            if(!LocalPath(root) || !Regex.IsMatch(id,@"\AMicrosoft\.VisualStudio\.Product\.(?:BuildTools|Community|Professional|Enterprise)\z"))continue;
            string version=item.TryGetProperty("catalog",out var catalog) && catalog.TryGetProperty("productDisplayVersion",out var value)?
                value.GetString()??"":"";
            if(!Regex.IsMatch(version,@"^\d+(\.\d+){1,3}$"))version=Text("installationVersion");
            instances.Add(new(root,id,version,Flag("isPrerelease"),Flag("isComplete") && Flag("isLaunchable") && !Flag("isRebootRequired")));
        }
        return [..instances.OrderBy(i=>i.Preview).ThenByDescending(i=>Discovery.ParseVersion(i.Version))
            .ThenByDescending(i=>i.Product.EndsWith(".BuildTools",StringComparison.Ordinal))];
    }
    static bool HasSdk()
    {
        foreach(string? root in new[]{Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows Kits\Installed Roots","KitsRoot10",null) as string,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Windows Kits","10")})
        {
            if(root==null || !SafeDirectory(root))continue;
            foreach(string set in Directories(Path.Combine(root,"Lib")))
            {
                string version=Path.GetFileName(set);
                if(SafeFile(Path.Combine(set,"um","x64","kernel32.lib")) && SafeFile(Path.Combine(set,"ucrt","x64","ucrt.lib")) &&
                    SafeFile(Path.Combine(root,"Include",version,"um","Windows.h")) && SafeFile(Path.Combine(root,"Include",version,"ucrt","stdio.h")))return true;
            }
        }
        return false;
    }
    static bool NativeTools(StudioInstance instance)
    {
        foreach(string vc in Directories(Path.Combine(instance.Root,"VC","Tools","MSVC")))
        {
            string bin=Path.Combine(vc,"bin","Hostx64","x64");
            if(SafeFile(Path.Combine(vc,"include","vector")) && SafeFile(Path.Combine(vc,"lib","x64","libcmt.lib")) &&
                new[]{"cl","link"}.All(id=>SafeFile(Path.Combine(bin,id+".exe")) && DevelopmentIdentity.Signed(id,Path.Combine(bin,id+".exe"))))
                return true;
        }
        return false;
    }
    public static async Task<ToolStatus?> Inspect(CancellationToken cancel)
    {
        var instances=await Instances(cancel);
        ToolStatus? attention=null;
        foreach(var instance in instances)
        {
            ToolStatus Status(Health health,string detail)=>new(ToolId.BuildTools,health,instance.Version,instance.Build,Ownership.SystemManaged,
                detail,Tools.Platform,DateTimeOffset.UtcNow,instance.Product);
            if(!instance.Ready || !SafeFile(instance.Build) || !DevelopmentIdentity.Signed("msbuild",instance.Build))
            {
                attention??=Status(Health.Untested,"Review the existing Visual Studio instance and any pending restart in Visual Studio Installer.");continue;
            }
            if(!NativeTools(instance) || !HasSdk())
            {
                attention??=Status(instance.Preview?Health.Untested:Health.Incompatible,"C++ compiler, linker, headers or Windows SDK incomplete.");continue;
            }
            var probe=Processes.StartInfo(instance.Build,"-nologo","-version");
            ToolActivation.Minimal(probe);probe.WorkingDirectory=Environment.SystemDirectory;
            var result=await Processes.Run(probe,15,cancel);
            cancel.ThrowIfCancellationRequested();
            if(result.ExitCode==0 && Regex.IsMatch(result.Output,@"\b\d+\.\d+\.\d+"))
                return Status(Health.Verified,"MSBuild ran. MSVC x64 and Windows SDK files detected. Test compilation in Development.");
            attention??=Status(Health.Untested,"MSBuild verification failed. Review Visual Studio Installer.");
        }
        return attention;
    }

    public static void ValidateInstaller(string path,string version)
    {
        if(!SafeFile(path))throw new InvalidDataException("Choose a local Build Tools installer.");
        WindowsTrust.Verify(path,"Microsoft Corporation");
        var product=FileVersionInfo.GetVersionInfo(path);
        if(!Discovery.Paths.Equals(product.OriginalFilename,"vs_buildtools.exe") || product.ProductVersion!=version ||
            !Discovery.Paths.Equals(product.ProductName,"Microsoft Visual Studio BuildTools"))
            throw new InvalidDataException("The selected download does not identify the expected Visual Studio Build Tools release.");
    }

    public static string[] Arguments(StudioInstance? instance,bool update)
    {
        if(instance==null && !update)return ["--wait","--add",Workload,"--includeRecommended"];
        if(instance is not {Ready:true,Preview:false} || !LocalPath(instance.Root))
            throw new InvalidOperationException("Use Visual Studio Installer to review this installation.");
        return update?["update","--installPath",instance.Root]:
            ["modify","--installPath",instance.Root,"--add",Workload,"--includeRecommended"];
    }
    static bool InUse()
    {
        foreach(string name in new[]{"devenv","MSBuild","VBCSCompiler","cl","link","clang-cl","nvcc","ServiceHub.Host.dotnet.x64"})
        {
            var matches=Process.GetProcessesByName(name);
            foreach(var p in matches)p.Dispose();
            if(matches.Length>0)return true;
        }
        return false;
    }
    internal static async Task Install(PlanEntry entry,string? package,string cache,Action handoff,CancellationToken cancel)
    {
        if(LocalData.PrivateTools || entry.Id!=ToolId.BuildTools || entry.Release is not {Format:PackageFormat.BuildTools} release)
            throw new InvalidOperationException("External Visual Studio setup is unavailable in a private-only environment.");
        var instances=await Instances(cancel);
        StudioInstance? existing=null;
        string program;
        if(entry.Current.Status==Health.Missing)
        {
            if(package==null || instances.Length>0 || SetupInspection.FindSystem(ToolId.BuildTools)!=null)
                throw new InvalidOperationException("Visual Studio discovery changed. Review the existing instance before installing.");
            program=Path.Combine(cache,"vs_BuildTools-"+Guid.NewGuid().ToString("N")+".exe");
            File.Copy(package,program,false);
        }
        else
        {
            existing=instances.SingleOrDefault(r=>Discovery.Paths.Equals(r.Build,entry.Current.Path) &&
                r.Product==entry.Current.Source && r.Version==entry.Current.Version);
            if(existing==null || !SafeDirectory(existing.Root))
                throw new InvalidOperationException("The reviewed Visual Studio instance changed. Refresh first.");
            program=Path.Combine(Installer,"setup.exe");
        }
        if(!SafeFile(program))throw new InvalidDataException("Review the Visual Studio Installer location.");
        using var locked=File.OpenRead(program);
        if(existing==null)
        {
            await PackageTransport.Verify(program,release.Files.Single(),cancel);
            ValidateInstaller(program,release.Version);
        }
        else WindowsTrust.Verify(program,"Microsoft Corporation");
        bool update=entry.Current.Working;
        var arguments=Arguments(existing,update);
        if(InUse())throw new InvalidOperationException("Visual Studio or a build is active. No change was started. Wait for it to finish.");
        cancel.ThrowIfCancellationRequested();
        // Keep the publisher's interactive license, UAC, component and restart dialogs.
        // Never set quiet, force, close-applications or a reboot option.
        var info=new ProcessStartInfo(program){UseShellExecute=true,WorkingDirectory=Environment.SystemDirectory};
        foreach(string arg in arguments)info.ArgumentList.Add(arg);
        handoff();
        using var child=Process.Start(info)??throw new InvalidOperationException("Windows could not start Visual Studio Installer.");
        await child.WaitForExitAsync(CancellationToken.None);
        if(child.ExitCode==3010)throw new InstallFailure("The installer has requested a restart. Save your work and choose when to restart. COG will not restart Windows.",child.ExitCode);
        if(child.ExitCode!=0)throw new InstallFailure("Visual Studio setup did not complete. Review Microsoft Visual Studio Installer before retrying.",child.ExitCode);
        var verified=await Inspect(cancel);
        if(verified is not {Working:true} || existing!=null && !Discovery.Paths.Equals(verified.Path,entry.Current.Path) ||
            (update || existing==null) && release.Version!=verified.Version)
            throw new InvalidOperationException("The requested Visual Studio version and C++ workload could not be verified. Review the selected instance in Visual Studio Installer.");
    }
}
