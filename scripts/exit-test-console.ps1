# Used only by window-smoke.ps1. Send normal keyboard input to the disposable
# CLI started by the test window. Never send input to the foreground desktop.
param([Parameter(Mandatory)][int]$TestProcess,[Parameter(Mandatory)][int]$WindowProcess,
    [Parameter(Mandatory)][string]$Project)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $Project
if((Split-Path -Parent $root) -ne [IO.Path]::GetTempPath().TrimEnd('\') -or
    (Split-Path -Leaf $root) -notmatch '^COG-window-[0-9a-f]{32}$' -or
    (Split-Path -Leaf $Project) -ne 'Orion München'){throw 'Not a smoke-test directory.'}
$chain=[Collections.Generic.List[int]]::new()
$current=Get-CimInstance Win32_Process -Filter "ProcessId=$TestProcess"
if($current.Name -ne 'codex.exe' -or !$current.CommandLine.Contains($Project) -or
    !$current.CommandLine.Contains('--no-daemon')){throw 'Not the test CLI.'}
while($current.ProcessId -ne $WindowProcess -and $chain.Count -lt 6){
    if($current.Name -notin 'cmd.exe','node.exe','codex.exe','pwsh.exe'){throw 'Unexpected parent.'}
    $chain.Add([int]$current.ProcessId)
    $parent=[int]$current.ParentProcessId
    $current=Get-CimInstance Win32_Process -Filter "ProcessId=$parent"
}
if($current.ProcessId -ne $WindowProcess -or $current.Name -notin 'COG.exe','COG-3.0.0-win-x64.exe' -or !$current.CommandLine.Contains((Join-Path $root 'profile'))){
    throw 'The target does not belong to this test.'
}
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Threading;
public static class CogOwnedConsole {
  [StructLayout(LayoutKind.Explicit, Size=20)]
  struct Key {
    [FieldOffset(0)] public ushort kind;
    [FieldOffset(4)] public int down;
    [FieldOffset(8)] public ushort repeat;
    [FieldOffset(10)] public ushort code;
    [FieldOffset(12)] public ushort scan;
    [FieldOffset(14)] public ushort character;
    [FieldOffset(16)] public uint modifiers;
  }
  [DllImport("kernel32")] static extern bool FreeConsole();
  [DllImport("kernel32")] static extern bool AttachConsole(int process);
  [DllImport("kernel32")] static extern int GetConsoleProcessList([Out]int[] processes,int size);
  [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr CreateFileW(string file,uint access,int share,IntPtr security,int mode,int flags,IntPtr template);
  [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool WriteConsoleInputW(IntPtr input,Key[] keys,int size,out int count);
  [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool ReadConsoleOutputCharacterW(IntPtr screen,[Out] char[] buffer,int length,int start,out int read);
  [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);
  public static int ExitDemo(int id,int[] own) {
    FreeConsole();
    if(!AttachConsole(id)) return 21;
    var input=CreateFileW("CONIN$",0xc0000000,3,IntPtr.Zero,3,0,IntPtr.Zero);
    var screen=CreateFileW("CONOUT$",0x80000000,3,IntPtr.Zero,3,0,IntPtr.Zero);
    try {
      if(input==new IntPtr(-1) || screen==new IntPtr(-1))return 22;
      bool prompt=false;
      for(int n=0,wait=0;n<8;) {
        int[] connected=new int[16];
        int length=GetConsoleProcessList(connected,connected.Length);
        if(length<2 || length>connected.Length || Array.IndexOf(connected,id)<0) return n>0 && prompt?0:23;
        for(int i=0;i<length;i++)
          if(connected[i]!=Environment.ProcessId && Array.IndexOf(own,connected[i])<0) return 24;
        // Inspect only the just-created, sign-out fixture's own console. Keep
        // no terminal text. A running process is insufficient evidence.
        if(!prompt && wait++<80){
          var data=new char[24000];
          if(ReadConsoleOutputCharacterW(screen,data,data.Length,0,out int copied)){
            string value=new string(data,0,copied).ToLowerInvariant();
            prompt=value.Contains("codex") && (value.Contains("sign in") || value.Contains("sign-in")
                   || value.Contains("welcome to codex") || value.Contains("use your own api key"));
            if(value.Contains("term is set") && value.Contains("dumb") && value.Contains("continue anyway? [y/n]")){
              var enter=new Key {kind=1,down=1,repeat=1,code=13,scan=28,character=13};
              var release=enter;release.down=0;
              WriteConsoleInputW(input,new[]{enter,release},2,out _);
              return 27;
            }
          }
          if(!prompt){Thread.Sleep(250);continue;}
        }
        // The first-run login chooser accepts Escape. The TUI accepts Ctrl+C.
        var key=n%4<2 ? new Key {kind=1,down=1,repeat=1,code=27,scan=1,character=27}
                      : new Key {kind=1,down=1,repeat=1,code=67,scan=46,character=3,modifiers=8};
        var up=key; up.down=0;
        if(!WriteConsoleInputW(input,new[]{key,up},2,out int count) || count!=2)return 25;
        n++;Thread.Sleep(650);
      }
      return prompt?0:26;
    }finally{CloseHandle(input);CloseHandle(screen);FreeConsole();}
  }
}
'@
exit [CogOwnedConsole]::ExitDemo($TestProcess,$chain.ToArray())
