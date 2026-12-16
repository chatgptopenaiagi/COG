// UI test helper. Reduce only this test process's rights. No accounts,
// credentials, policy changes or global environment changes are involved.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

public static class CogRestrictedTest
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Startup
    {
        public int Size;
        public IntPtr Reserved,Desktop,Title;
        public int X,Y,Width,Height,CharsX,CharsY,Attributes,Flags;
        public short Show,ReservedSize;
        public IntPtr Extra,Input,Output,Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessHandles { public IntPtr Process,Thread; public int ProcessId,ThreadId; }

    [DllImport("advapi32.dll",SetLastError=true)]
    static extern bool SaferCreateLevel(int scope,int level,int open,out IntPtr policy,IntPtr reserved);
    [DllImport("advapi32.dll",SetLastError=true)]
    static extern bool SaferComputeTokenFromLevel(IntPtr policy,IntPtr caller,out IntPtr result,int flags,IntPtr reserved);
    [DllImport("advapi32.dll")]static extern bool SaferCloseLevel(IntPtr policy);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool CreateProcessAsUserW(IntPtr token,string executable,StringBuilder command,IntPtr processAttributes,
        IntPtr threadAttributes,bool inherit,int flags,IntPtr environment,string workingDirectory,ref Startup startup,out ProcessHandles handles);

    public static Process Start(ProcessStartInfo info)
    {
        string path=Path.GetFullPath(info.FileName);
        if(!Regex.IsMatch(Path.GetFileName(path),@"^COG(?:-3\.0\.0-win-x64)?\.exe$",RegexOptions.IgnoreCase) ||
           FileVersionInfo.GetVersionInfo(path).FileMajorPart!=3 || info.ArgumentList.Count!=3 ||
           info.ArgumentList[0]!="--profile" || info.ArgumentList[2]!="--private-tools")
            throw new ArgumentException("Expected a COG 3 private installation test.");
        string profile=Path.GetFullPath(info.ArgumentList[1]);
        string relative=Path.GetRelativePath(Path.GetTempPath(),profile);
        if(!Regex.IsMatch(relative,@"^COG-window-[0-9a-f]{32}\\profile$"))
            throw new ArgumentException("Expected a temporary test profile.");
        if(!SaferCreateLevel(1,0x20000,1,out var policy,IntPtr.Zero))
            throw new Win32Exception();
        IntPtr token=IntPtr.Zero,environment=IntPtr.Zero;
        var handles=new ProcessHandles();
        try
        {
            if(!SaferComputeTokenFromLevel(policy,IntPtr.Zero,out token,0,IntPtr.Zero))
                throw new Win32Exception();
            using(var identity=new WindowsIdentity(token))
                if(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                    throw new InvalidOperationException("The child would retain administrator rights.");
            var setup=new Startup{Size=Marshal.SizeOf<Startup>()};
            var variables=info.Environment.OrderBy(entry=>entry.Key,StringComparer.OrdinalIgnoreCase)
                .Select(pair=>pair.Key+"="+pair.Value);
            environment=Marshal.StringToHGlobalUni(string.Join("\0",variables)+"\0");
            var command=new StringBuilder("\""+path+"\" --profile \""+profile+"\" --private-tools");
            if(!CreateProcessAsUserW(token,path,command,IntPtr.Zero,IntPtr.Zero,false,0x400,
                environment,info.WorkingDirectory,ref setup,out handles))
                throw new Win32Exception();
            var child=Process.GetProcessById(handles.ProcessId);
            _=child.Handle; // Hold a handle across exit to collect the real exit status.
            return child;
        }
        finally
        {
            if(handles.Process!=IntPtr.Zero)CloseHandle(handles.Process);
            if(handles.Thread!=IntPtr.Zero)CloseHandle(handles.Thread);
            if(environment!=IntPtr.Zero)Marshal.FreeHGlobal(environment);
            if(token!=IntPtr.Zero)CloseHandle(token);
            SaferCloseLevel(policy);
        }
    }
}
