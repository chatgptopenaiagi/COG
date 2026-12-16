using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Cog;

// Match only the installer-selected current release. Neither scanning every
// release nor guessing the newest version is safe during an in-progress update.
public static class StandalonePackage
{
    static string Current(string home)=>Path.Combine(home,"packages","standalone","current");
    public static IEnumerable<string> Launchers(string home)
    {
        if(!Path.IsPathFullyQualified(home))yield break;
        string folder=Current(home);
        yield return Path.Combine(folder,"bin","codex.exe");
        yield return Path.Combine(folder,"codex.exe");
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder buffer,uint length,uint flags);
    static string PhysicalPath(string path)
    {
        using var handle=File.OpenHandle(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        var buffer=new StringBuilder(32768);
        uint count=GetFinalPathNameByHandle(handle,buffer,(uint)buffer.Capacity,0);
        if(count==0 || count>=buffer.Capacity) throw new IOException();
        string result=buffer.ToString();
        return result.StartsWith(@"\\?\") ? result[4..] : result;
    }

    public static string? VerifiedRoot(string home,string entry,string version)
    {
        try
        {
            if(!Path.IsPathFullyQualified(home) || !Discovery.Paths.Equals(Path.GetFileName(entry),"codex.exe"))return null;
            var current=new DirectoryInfo(Current(home));
            if(!current.Exists || current.ResolveLinkTarget(true) is not DirectoryInfo active)return null;
            string releases=Path.Combine(current.Parent!.FullName,"releases");
            if(!Discovery.Paths.Equals(active.Parent?.FullName,releases) ||
               !active.Name.StartsWith(version+"-",StringComparison.OrdinalIgnoreCase))return null;
            string file=PhysicalPath(entry);
            if(Discovery.Paths.Equals(file,Path.Combine(active.FullName,"codex.exe")) &&
               File.Exists(Path.Combine(active.FullName,"rg.exe")))return active.FullName;
            if(!Discovery.Paths.Equals(file,Path.Combine(active.FullName,"bin","codex.exe"))) return null;
            string manifest=Path.Combine(active.FullName,"codex-package.json");
            if(new FileInfo(manifest).Length>128_000)return null;
            using var json=JsonDocument.Parse(File.ReadAllBytes(manifest));
            var metadata=json.RootElement;
            return metadata.GetProperty("version").GetString()==version &&
                metadata.GetProperty("variant").GetString()=="codex" &&
                metadata.GetProperty("entrypoint").GetString()?.Replace('\\','/')=="bin/codex.exe" ? active.FullName:null;
        }
        catch{return null;}
    }
}
