using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cog;

public sealed record GraphicsInfo(string Name,string Vendor,string Driver,int? Status,long? DedicatedMiB=null,long? FreeMiB=null,
    string Compute="",bool DriverRead=false)
{
    public string State=>Status switch
    {
        null=>"Windows status unavailable",0=>"Windows reports normal operation",
        43=>"Windows Code 43 • device reported a problem",_=>"Windows device problem code "+Status
    };
    public string Describe()=>Name+"   •   "+Vendor+"\n"+State+(Driver!=""?"   •   driver "+Driver:"")+
        (DedicatedMiB.HasValue?"\nDedicated memory "+DedicatedMiB.Value.ToString("N0")+" MiB":"")+
        (FreeMiB.HasValue?"   •   free "+FreeMiB.Value.ToString("N0")+" MiB":"")+
        (DriverRead?"\nNVIDIA driver responding   •   CUDA capability "+Compute:"");
}
public sealed record HardwareReport(string Cpu,int? Cores,int Threads,string Architecture,ulong TotalMemory,ulong AvailableMemory,
    long DiskFree,bool? Virtualization,bool? Hypervisor,GraphicsInfo[] Adapters,string[] Targets,DateTimeOffset Checked)
{
    public string Summary(DevelopmentState state)
    {
        static string Status(bool? flag)=>flag==null?"not reported":flag.Value?"yes":"no";
        var text=new StringBuilder(Cpu+"   •   "+Architecture)
            .AppendLine().AppendLine((Cores.HasValue?Cores+" physical cores   •   ":"")+Threads+" logical processors")
            .AppendLine((TotalMemory>0?EngineeringTable.Bytes((long)AvailableMemory)+" available of "+
                EngineeringTable.Bytes((long)TotalMemory)+" RAM":"Memory unavailable")+
                (DiskFree>0?"   •   "+EngineeringTable.Bytes(DiskFree)+" disk free":""))
            .AppendLine("Virtualization in firmware   "+Status(Virtualization)+"   •   Hypervisor present   "+Status(Hypervisor));
        foreach(var gpu in Adapters)text.AppendLine().AppendLine(gpu.Describe());
        var cuda=state.Instruments.FirstOrDefault(r=>r.Id=="nvcc" && r.Condition==ToolCondition.Verified && r.Level>=VerificationLevel.Runtime);
        text.AppendLine().AppendLine(cuda==null?"CUDA calculation unverified. Run the CUDA workload to measure it.":
            "CUDA sample passed   •   "+cuda.Version+"   •   "+cuda.LastSuccess?.ToLocalTime().ToString("g"));
        if(Targets.Length>0)text.AppendLine("Artifact targets verified   "+string.Join(", ",Targets));
        if(Adapters.Length==0)text.AppendLine("No display driver details available.");
        return text.ToString().Trim();
    }
}

public static class HardwareOverview
{
    // Project no host name, user, serial numbers, hardware identifiers or network information.
    const string Collect="""
        [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
        $cpu=@(Get-CimInstance -ClassName Win32_Processor -Property Name,NumberOfCores,NumberOfLogicalProcessors,VirtualizationFirmwareEnabled -ErrorAction SilentlyContinue)
        $machine=Get-CimInstance -ClassName Win32_ComputerSystem -Property HypervisorPresent -ErrorAction SilentlyContinue
        $cards=@(Get-CimInstance -ClassName Win32_VideoController -Property Name,AdapterCompatibility,DriverVersion,ConfigManagerErrorCode -ErrorAction SilentlyContinue | Select-Object Name,AdapterCompatibility,DriverVersion,ConfigManagerErrorCode)
        [ordered]@{
          Cpu=$cpu[0].Name
          Physical=($cpu|Measure-Object -Property NumberOfCores -Sum).Sum
          Logical=($cpu|Measure-Object -Property NumberOfLogicalProcessors -Sum).Sum
          Firmware=$cpu[0].VirtualizationFirmwareEnabled
          Hypervisor=$machine.HypervisorPresent
          Adapters=$cards
        } | ConvertTo-Json -Compress -Depth 4
        """;
    public static string? NvidiaProgram()
    {
        foreach(string path in new[]{Path.Combine(Environment.SystemDirectory,"nvidia-smi.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"NVIDIA Corporation","NVSMI","nvidia-smi.exe")}
            .Concat(Discovery.OnPath("nvidia-smi.exe")).Distinct(Discovery.Paths))
            if(DevelopmentSources.SafeFile(path) && (DevelopmentIdentity.Signed("nvidia-smi",path) ||
                Discovery.Paths.Equals(Path.GetDirectoryName(path),Environment.SystemDirectory)))return path;
        return null;
    }
    static string Read(JsonElement row,string key)=>row.TryGetProperty(key,out var v)?v.ToString().Trim():"";
    public static async Task<HardwareReport> Read(DevelopmentState state,string folder,CancellationToken cancel)
    {
        var resources=ResourceMonitor.Sample(folder,cancel);
        string cpu="CPU information unavailable";
        int? cores=null;
        int threads=Environment.ProcessorCount;
        bool? firmware=null,hypervisor=null;
        var cards=new List<GraphicsInfo>();
        if(File.Exists(Processes.WindowsPowerShell))
        {
            var psi=Processes.StartInfo(Processes.WindowsPowerShell,"-NoLogo","-NonInteractive","-NoProfile","-Command",Collect);
            psi.WorkingDirectory=Environment.SystemDirectory;
            psi.StandardOutputEncoding=Encoding.UTF8;
            ToolActivation.Minimal(psi);
            var result=await Processes.Run(psi,10,cancel);
            cancel.ThrowIfCancellationRequested();
            try
            {
                using var doc=JsonDocument.Parse(result.StandardOutput);
                var row=doc.RootElement;
                if(Read(row,"Cpu") is {Length:>0} name)cpu=name;
                if(int.TryParse(Read(row,"Physical"),out int c) && c>0)cores=c;
                if(int.TryParse(Read(row,"Logical"),out int t) && t>0)threads=t;
                if(bool.TryParse(Read(row,"Firmware"),out bool v))firmware=v;
                if(bool.TryParse(Read(row,"Hypervisor"),out bool h))hypervisor=h;
                foreach(var gpu in row.GetProperty("Adapters").EnumerateArray())
                    cards.Add(new(Read(gpu,"Name"),Read(gpu,"AdapterCompatibility"),Read(gpu,"DriverVersion"),
                        int.TryParse(Read(gpu,"ConfigManagerErrorCode"),out int code)?code:null));
            }
            catch(Exception e) when(e is InvalidOperationException or JsonException or KeyNotFoundException){}
        }
        foreach(var (name,mb) in GraphicsMemory.Query())
        {
            int i=cards.FindIndex(g=>Discovery.Paths.Equals(name,g.Name));
            if(i>=0)cards[i]=cards[i] with {DedicatedMiB=mb};else cards.Add(new(name,"","",null,mb));
        }
        if(NvidiaProgram() is {} program)
        {
            string[] results=await Discovery.Query(program,cancel,
                "--query-gpu=name,driver_version,memory.total,memory.free,compute_cap","--format=csv,noheader,nounits");
            foreach(string item in results)
            {
                var parts=item.Split(',',StringSplitOptions.TrimEntries);
                if(parts.Length!=5 || !Regex.IsMatch(parts[0],@"^[\w .()/-]{1,120}$") || !long.TryParse(parts[2],out long total) ||
                   !long.TryParse(parts[3],out long free))continue;
                int index=cards.FindIndex(g=>!g.DriverRead && Discovery.Paths.Equals(g.Name,parts[0]));
                var row=new GraphicsInfo(parts[0],"NVIDIA",parts[1],index>=0?cards[index].Status:null,total,free,parts[4],true);
                if(index>=0)cards[index]=row;else cards.Add(row);
            }
        }
        var ram=await resources;
        return new(cpu,cores,threads,Tools.Platform,ram.MemoryTotal,ram.MemoryTotal-ram.MemoryUsed,ram.DiskFree,firmware,hypervisor,
            [..cards],state.Instruments.Where(t=>t.Level>=VerificationLevel.Target && t.Condition==ToolCondition.Verified)
                .SelectMany(t=>t.Architectures).Distinct().Order().ToArray(),DateTimeOffset.UtcNow);
    }
}

// DXGI reports dedicated memory with a pointer-sized field. Win32_VideoController.AdapterRAM
// is a 32-bit property, so using it alone would truncate some cards above 4 GiB.
internal static class GraphicsMemory
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Description
    {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
        public uint Vendor,Device,Subsystem,Revision;
        public nuint DedicatedVideo,DedicatedSystem,Shared;
        public uint LowPart,HighPart,Flags;
    }
    [ComImport,Guid("770aae78-f26f-4dba-a829-253c83d1b387"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFactory
    {
        void SetPrivateData();void SetPrivateDataInterface();void GetPrivateData();void GetParent();
        void EnumAdapters();void MakeWindowAssociation();void GetWindowAssociation();void CreateSwapChain();void CreateSoftwareAdapter();
        [PreserveSig]int EnumAdapters1(uint index,out IAdapter adapter);
        void IsCurrent();
    }
    [ComImport,Guid("29038f61-3839-4626-91fd-086879011a05"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAdapter
    {
        void SetPrivateData();void SetPrivateDataInterface();void GetPrivateData();void GetParent();
        void EnumOutputs();void GetDesc();void CheckInterfaceSupport();
        [PreserveSig]int GetDesc1(out Description descriptor);
    }
    [DllImport("dxgi.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int CreateDXGIFactory1(in Guid iid,out IFactory factory);
    public static List<(string,long)> Query()
    {
        var results=new List<(string,long)>();
        try
        {
            if(CreateDXGIFactory1(typeof(IFactory).GUID,out var factory)!=0)return results;
            try
            {
                for(uint i=0;i<32 && factory.EnumAdapters1(i,out var adapter)==0;i++)
                {
                    try
                    {
                        if(adapter.GetDesc1(out var desc)==0 && (desc.Flags&2)==0)
                            results.Add((desc.Name,(long)desc.DedicatedVideo/1048576));
                    }
                    finally{Marshal.ReleaseComObject(adapter);}
                }
            }
            finally{Marshal.ReleaseComObject(factory);}
        }
        catch(Exception e) when(e is COMException or DllNotFoundException or EntryPointNotFoundException or PlatformNotSupportedException){}
        return results;
    }
}
