using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace Cog;

// IPC carries only the active code and allowlisted states. No file or command argument contains the code.
public sealed class DeviceCodeTerminal : IDisposable
{
    public const string AuthorizationUrl = "https://auth.openai.com/codex/device";
    private readonly CancellationTokenSource stop = new();
    private readonly Channel<string> frames = Channel.CreateBounded<string>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly NamedPipeServerStream pipe;
    private readonly Process process;
    private readonly Task writer;
    private sealed class Frame
    {
        public Frame() { }
        public string? Code { get; set; }
        public DeviceLoginState State { get; set; }
    }
    public DeviceCodeTerminal(string powerShell, string cogExecutable)
    {
        string name = "COG-device-" + Guid.NewGuid().ToString("N");
        pipe = new(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var command = "$cogViewer = Start-Process -FilePath " + Processes.QuotePs(cogExecutable) +
            " -ArgumentList @('--device-code-terminal', " + Processes.QuotePs(name) + ") -NoNewWindow -Wait -PassThru; exit $cogViewer.ExitCode";
        var info = Processes.StartInfo(powerShell, "-NoLogo", "-NoProfile", "-Command", command);
        info.CreateNoWindow = false;
        // Shell launch gives the viewer its own visible console instead of inheriting a redirected parent pipe.
        // Authentication stays in COG's managed process; this viewer receives only the local pipe name.
        info.UseShellExecute = true;
        info.WindowStyle = ProcessWindowStyle.Normal;
        try { process = Process.Start(info) ?? throw new InvalidOperationException(); }
        catch { pipe.Dispose(); stop.Dispose(); throw; }
        writer = Write();
    }
    public void Update(DeviceLoginUpdate update)
    {
        string? code = update.State == DeviceLoginState.AwaitingAuthorization && DeviceOutputParser.IsCode(update.Code) ? update.Code : null;
        frames.Writer.TryWrite(JsonSerializer.Serialize(new Frame { State = update.State, Code = code }));
    }
    private async Task Write()
    {
        try
        {
            await pipe.WaitForConnectionAsync(stop.Token);
            await using var output = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            await foreach (string frame in frames.Reader.ReadAllAsync(stop.Token)) await output.WriteLineAsync(frame.AsMemory(), stop.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException) { }
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AttachConsole(uint processId);
    public static async Task RunClient(string name)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"\ACOG-device-[a-f0-9]{32}\z")) return;
        if (!AttachConsole(uint.MaxValue) && Marshal.GetLastWin32Error() != 5) return;
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        using var connection = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await connection.ConnectAsync(10000);
            using var input = new StreamReader(connection, Encoding.UTF8);
            while (await input.ReadLineAsync() is { } text)
            {
                var frame = JsonSerializer.Deserialize<Frame>(text);
                if (frame is null || !Enum.IsDefined(frame.State)) continue;
                try { Console.Clear(); } catch (IOException) { }
                Console.WriteLine("COG - DEVICE AUTHORIZATION\n");
                if (frame.State == DeviceLoginState.AwaitingAuthorization && DeviceOutputParser.IsCode(frame.Code))
                {
                    Console.WriteLine("DEVICE CODE: " + frame.Code);
                    Console.WriteLine("\n" + AuthorizationUrl);
                    Console.WriteLine("\nUse Copy Code in COG and finish sign-in in your browser or on another device.");
                }
                else Console.WriteLine("Status: " + frame.State);
                Console.WriteLine("\nCancel or close the COG login dialog to end this attempt.");
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or JsonException) { }
        finally { try { Console.Clear(); } catch (IOException) { } Console.WriteLine("COG login display closed. Temporary code cleared."); }
    }
    public void Dispose()
    {
        frames.Writer.TryComplete(); stop.Cancel(); pipe.Dispose();
        try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
        process.Dispose();
        _ = writer.ContinueWith(_ => stop.Dispose(), TaskScheduler.Default);
    }
}

// Clipboard behavior is shared by the native dialog and deterministic tests.
public sealed class TemporaryCodeClipboard(Func<string?> read, Action<string> write, Action clear)
{
    private string? copied;
    public void Copy(string code) { if (!DeviceOutputParser.IsCode(code)) throw new ArgumentException("Invalid device code"); write(code); copied = code; }
    public void Clear()
    {
        try { if (copied is not null && read() == copied) clear(); }
        finally { copied = null; }
    }
}
