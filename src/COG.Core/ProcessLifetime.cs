using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Cog;

// Own only processes started here. A child inheriting stdout can keep a discarded
// stream open after the protocol server has already acknowledged EOF and exited.
public sealed class StdioProbe : IDisposable
{
    private readonly ProcessLifetime children;
    private readonly CancellationTokenSource streams;
    private bool disposed;
    public Process Child { get; }

    public StdioProbe(ProcessStartInfo info, bool discardOutput = false)
    {
        if (info.UseShellExecute || !info.CreateNoWindow)
            throw new ArgumentException("Only hidden protocol clients can use a private job.", nameof(info));
        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
        Child = Process.Start(info) ?? throw new InvalidOperationException("The protocol client could not start.");
        try { children = new ProcessLifetime(Child); }
        catch { Child.Dispose(); throw; }
        streams = new();
        try
        {
            Discard(Child.StandardError);
            if (discardOutput) Discard(Child.StandardOutput);
        }
        catch { Dispose(); throw; }
    }

    private void Discard(StreamReader reader)
    {
        var drain = reader.BaseStream.CopyToAsync(Stream.Null, streams.Token);
        _ = drain.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }

    public async Task<int> CloseInputAsync(TimeSpan timeout, CancellationToken token)
    {
        Child.StandardInput.Close();
        await Child.WaitForExitAsync(token).WaitAsync(timeout, token);
        return Child.ExitCode;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        children.Dispose();
        streams.Cancel();
        Child.StandardOutput.Dispose();
        Child.StandardError.Dispose();
        try { Child.StandardInput.Dispose(); } catch (IOException) { /* closed by peer */ }
        Child.Dispose();
        streams.Dispose();
    }
}

// A private Windows job bounds children of hidden probes and login attempts. Visible user terminals are not enrolled.
internal sealed class ProcessLifetime : IDisposable
{
    private readonly SafeFileHandle handle;
    [StructLayout(LayoutKind.Sequential)] private struct BasicLimits { public long ProcessTime, JobTime; public uint Flags; public UIntPtr Minimum, Maximum; public uint ActiveProcesses; public UIntPtr Affinity; public uint Priority, Scheduling; }
    [StructLayout(LayoutKind.Sequential)] private struct IoCounters { public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes; }
    [StructLayout(LayoutKind.Sequential)] private struct ExtendedLimits { public BasicLimits Basic; public IoCounters Io; public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref ExtendedLimits limits, uint length);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
    public ProcessLifetime(Process process)
    {
        handle = CreateJobObject(IntPtr.Zero, null);
        var limits = new ExtendedLimits { Basic = new BasicLimits { Flags = 0x2000 } };
        if (handle.IsInvalid || !SetInformationJobObject(handle, 9, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()) || !AssignProcessToJobObject(handle, process.Handle))
        {
            handle.Dispose();
            if(process.HasExited)return;
            try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
            throw new InvalidOperationException("Windows could not establish a bounded process lifetime.");
        }
    }
    public void Dispose() => handle.Dispose();
}
