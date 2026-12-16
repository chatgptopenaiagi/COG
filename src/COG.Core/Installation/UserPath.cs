using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Cog;

public sealed record PathChange(ToolId Id,string Name,string Directory,string Before,string After,
    RegistryValueKind Kind,bool WasPresent,bool Remove,bool Shadowed)
{
    public bool Changed=>Before!=After;
}
public static class UserPath
{
    static bool Same(string value,string folder)
    {
        try
        {
            string expanded=Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
            return Path.IsPathFullyQualified(expanded) &&
                Discovery.Paths.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(expanded)),folder);
        }
        catch{return false;}
    }
    public static PathChange Prepare(ToolId id,string name,string folder,string raw,RegistryValueKind kind,bool present,bool remove,string? machine=null)
    {
        if(kind is not (RegistryValueKind.ExpandString or RegistryValueKind.String) ||
            !Path.IsPathFullyQualified(folder) || folder.IndexOfAny([';','%','"','\r','\n'])>=0 || Path.GetFileName(name)!=name)
            throw new InvalidOperationException("The selected directory or registry type is unsuitable for a permanent PATH entry.");
        string directory=Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var entries=raw.Split(';').ToList();
        string next=raw;
        bool shadowed=false;
        if(remove)
        {
            int position=entries.FindLastIndex(s=>Discovery.Paths.Equals(s,directory));
            if(position<0)throw new InvalidOperationException("The registered entry changed. No unrelated PATH value was removed.");
            entries.RemoveAt(position);
            next=string.Join(';',entries);
        }
        else
        {
            var locations=(machine??"").Split(';').Concat(entries).ToArray();
            if(!locations.Any(s=>Same(s,directory)))
                next=raw+(raw.Length==0 || raw.EndsWith(';')?"":";")+directory;
            string[] names=[".exe",".cmd",".bat",".ps1"];
            foreach(string item in locations)
            {
                string existing=Environment.ExpandEnvironmentVariables(item.Trim().Trim('"'));
                if(Same(existing,directory))break;
                if(Path.IsPathFullyQualified(existing) && !existing.StartsWith(@"\\") &&
                    names.Any(e=>File.Exists(Path.Combine(existing,Path.GetFileNameWithoutExtension(name)+e)))){shadowed=true;break;}
            }
        }
        if(next.Length>=32760)throw new InvalidOperationException("The resulting user PATH is too long. Use COG-only activation.");
        return new(id,name,directory,raw,next,kind,present,remove,shadowed);
    }
    static (string Raw,RegistryValueKind Kind,bool Exists) Read(RegistryKey key)
    {
        object? value=key.GetValue("Path",null,RegistryValueOptions.DoNotExpandEnvironmentNames);
        if(value==null)return ("",RegistryValueKind.ExpandString,false);
        if(value is not string text)throw new InvalidDataException("This PATH value is not a string.");
        return (text,key.GetValueKind("Path"),true);
    }
    public static PathChange Preview(InstallIndex index,ToolId id,bool remove)
    {
        var path=index.Executable(id);
        if(remove && !index.Registered.ContainsKey(id))throw new InvalidOperationException("There is no COG-created PATH entry to remove.");
        if(!remove && (index.Selected(id)==null || !Discovery.ValidFile(path) || Path.GetExtension(path!).ToLowerInvariant() is not (".cmd" or ".exe" or ".bat")))
            throw new InvalidOperationException("Select a verified private Windows launcher. JavaScript entry points use COG-only activation.");
        if(!remove && index.Registered.ContainsKey(id))throw new InvalidOperationException("Remove the old registration before adding this version.");
        using var key=Registry.CurrentUser.OpenSubKey("Environment")??throw new InvalidOperationException("Windows user environment unavailable.");
        var state=Read(key);
        return Prepare(id,Path.GetFileName(path)??SetupInspection.FileName(id),remove?index.Registered[id]:Path.GetDirectoryName(path!)!,
            state.Raw,state.Kind,state.Exists,remove,Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.Machine));
    }
    [DllImport("userenv.dll",SetLastError=true)] static extern bool CreateEnvironmentBlock(out IntPtr block,IntPtr token,bool inherit);
    [DllImport("userenv.dll")] static extern bool DestroyEnvironmentBlock(IntPtr block);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr window,uint msg,UIntPtr wParam,string lParam,uint flags,uint timeout,out IntPtr result);
    static string FreshPath()
    {
        using var user=WindowsIdentity.GetCurrent();
        if(!CreateEnvironmentBlock(out var data,user.Token,false))throw new InvalidOperationException("Windows could not rebuild the user environment.");
        try
        {
            IntPtr at=data;
            while(Marshal.PtrToStringUni(at) is {Length:>0} value)
            {
                if(value.StartsWith("PATH=",StringComparison.OrdinalIgnoreCase))return value[5..];
                at=IntPtr.Add(at,2*(value.Length+1));
            }
            return "";
        }
        finally{DestroyEnvironmentBlock(data);}
    }
    public static async Task Apply(InstallStore store,PathChange change,CancellationToken cancel)
    {
        if(!change.Changed)return;
        using var guard=store.Acquire();
        var index=store.Load();
        if(Preview(index,change.Id,change.Remove)!=change)throw new InvalidOperationException("PATH changed during the preview. Refresh and retry.");
        string backup=Path.Combine(store.State,"path-"+change.Id+".dpapi");
        if(!change.Remove)
        {
            var receipt=index.Selected(change.Id)!;
            if(receipt.TreeHash!=await InstallFiles.Fingerprint(receipt.Directory,cancel))
                throw new InvalidDataException("The private version changed. Verify or repair it before registering.");
            LocalData.AtomicWrite(backup,Dpapi.Protect(JsonSerializer.SerializeToUtf8Bytes(change)));
        }
        using var key=Registry.CurrentUser.OpenSubKey("Environment",true)??throw new InvalidOperationException("Windows did not grant access to user PATH.");
        if(Read(key)!=(change.Before,change.Kind,change.WasPresent))throw new InvalidOperationException("Concurrent environment change. Refresh the preview.");
        var next=change.After;
        bool delete=false;
        if(change.Remove && File.Exists(backup))
        {
            var original=JsonSerializer.Deserialize<PathChange>(Dpapi.Unprotect(File.ReadAllBytes(backup)))!;
            if(original.After==change.Before){next=original.Before;delete=!original.WasPresent;}
        }
        if(delete)key.DeleteValue("Path");else key.SetValue("Path",next,change.Kind);
        try
        {
            var rebuilt=FreshPath();
            var cmd=Processes.StartInfo(Processes.CommandPrompt,"/d","/v:off","/u","/c","set PATH");
            cmd.StandardOutputEncoding=Encoding.Unicode;
            cmd.Environment["PATH"]=rebuilt;
            cmd.WorkingDirectory=Environment.SystemDirectory;
            var result=await Processes.Run(cmd,6,cancel);
            string line=result.Output.Split('\n').FirstOrDefault(s=>s.StartsWith("Path=",StringComparison.OrdinalIgnoreCase))??"Path=";
            if(result.ExitCode!=0 || line[5..].TrimEnd('\r')!=rebuilt ||
                !change.Remove && !rebuilt.Split(';').Any(v=>Same(v,change.Directory)))
                throw new InvalidOperationException("A fresh process could not verify the new PATH.");
            if(change.Remove)index.Registered.Remove(change.Id);else index.Registered.Add(change.Id,change.Directory);
            store.Save(index);
        }
        catch
        {
            if(Read(key)==(next,delete?RegistryValueKind.ExpandString:change.Kind,!delete))
            {
                if(change.WasPresent)key.SetValue("Path",change.Before,change.Kind);else key.DeleteValue("Path",false);
            }
            throw;
        }
        SendMessageTimeout(new IntPtr(0xffff),0x1a,UIntPtr.Zero,"Environment",2,1000,out _);
    }
}
