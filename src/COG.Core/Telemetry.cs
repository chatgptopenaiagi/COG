using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Cog;

public sealed record ResourceSample(double? Cpu,ulong MemoryUsed,ulong MemoryTotal,long DiskFree,long DiskTotal,
    string Gpu,string Vram,string Adapter,CodexProcess[] Processes,DateTimeOffset Checked)
{
    public string CpuText=>Cpu is {} v?$"{v:F0}%":"Unknown";
    public string MemoryText=>MemoryTotal>0?$"{MemoryUsed/1073741824d:F1} / {MemoryTotal/1073741824d:F1} GB":"Unknown";
    public string DiskText=>DiskTotal>0?$"{DiskFree/1073741824d:F1} / {DiskTotal/1073741824d:F1} GB free":"Unknown";
    public string Summary=>MemoryTotal==0 || DiskTotal==0 ? "Partial readings" :
        MemoryTotal-MemoryUsed<512UL*1024*1024 || DiskFree<512L*1024*1024 ? "Low available resources" :
        "Normal memory and disk capacity";
}
public static class ResourceMonitor
{
    [StructLayout(LayoutKind.Sequential)] private struct MemoryStatus { public uint Length,Load; public ulong TotalPhysical,AvailablePhysical,TotalPage,AvailablePage,TotalVirtual,AvailableVirtual,Extended; }
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus value);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    public static async Task<ResourceSample> Sample(string directory,CancellationToken cancel)
    {
        bool initial=GetSystemTimes(out long idle,out long kernel,out long user);
        var gpu=Discovery.OnPath("nvidia-smi.exe").FirstOrDefault();
        var gpuTask=gpu==null?Task.FromResult<string[]>([]):Discovery.Query(gpu,cancel,"--query-gpu=name,utilization.gpu,memory.used,memory.total","--format=csv,noheader,nounits");
        long free=0,total=0;
        try
        {
            var disk=new DriveInfo(Path.GetPathRoot(directory)!);
            free=disk.AvailableFreeSpace; total=disk.TotalSize;
        }
        catch{}
        var memory=new MemoryStatus{Length=(uint)Marshal.SizeOf<MemoryStatus>()};
        _=GlobalMemoryStatusEx(ref memory);
        var processes=CodexProcesses.Snapshot();
        await Task.Delay(350,cancel);
        double? usage=null;
        if(initial && GetSystemTimes(out long i,out long k,out long u))
        {
            long delta=k-kernel+u-user;
            if(delta>0) usage=Math.Clamp(100d*(delta-(i-idle))/delta,0,100);
        }
        string load="Unknown",vram="Unknown",adapter="No NVIDIA reading";
        var parts=(await gpuTask).FirstOrDefault()?.Split(',',StringSplitOptions.TrimEntries);
        if(parts?.Length==4 && Regex.IsMatch(parts[0],@"^[\w .()/-]{1,120}$"))
        {
            adapter=parts[0];
            if(int.TryParse(parts[1],CultureInfo.InvariantCulture,out int percent) && percent is >=0 and <=100) load=percent+"%";
            if(int.TryParse(parts[2],out int used) && int.TryParse(parts[3],out int capacity)) vram=$"{used:N0} / {capacity:N0} MiB";
        }
        return new(usage,memory.TotalPhysical-memory.AvailablePhysical,memory.TotalPhysical,free,total,
            load,vram,adapter,processes,DateTimeOffset.UtcNow);
    }
}
