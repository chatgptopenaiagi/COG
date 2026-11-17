using System.Diagnostics;
using System.Text;

namespace Cog;

public sealed record CommandResult(int ExitCode, string Output, bool TimedOut = false);
public static class Processes
{
    public static string QuotePs(string value) => "'" + value.Replace("'", "''") + "'";
    public static ProcessStartInfo StartInfo(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }
    public static async Task<CommandResult> Run(ProcessStartInfo info, int seconds = 15, CancellationToken token = default)
    {
        info.RedirectStandardOutput = true; info.RedirectStandardError = true;
        using var process = new Process { StartInfo = info };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            process.Start();
            using var children = new ProcessLifetime(process);
            var stdout = ReadBounded(process.StandardOutput, timeout.Token); var stderr = ReadBounded(process.StandardError, timeout.Token);
            var completion = Task.WhenAll(stdout, stderr, process.WaitForExitAsync(timeout.Token));
            try { await completion.WaitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
                // A detached child may retain a pipe even after its parent exits. The deadline
                // covers stream completion too; never wait indefinitely for inherited handles.
                _ = completion.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return new(-1, "", true);
            }
            return new(process.ExitCode, (await stdout) + "\n" + (await stderr));
        }
        catch (System.ComponentModel.Win32Exception) { return new(-1, ""); }
        catch (InvalidOperationException) { return new(-1, ""); }
    }
    private static async Task<string> ReadBounded(StreamReader stream, CancellationToken token)
    {
        var text = new StringBuilder(); var buffer = new char[2048]; int count;
        while ((count = await stream.ReadAsync(buffer.AsMemory(), token)) > 0) if (text.Length < 65536) text.Append(buffer, 0, Math.Min(count, 65536 - text.Length));
        return text.ToString();
    }
    public static ProcessStartInfo Codex(Settings settings, bool terminal, params string[] arguments)
    {
        if (!File.Exists(settings.PowerShellPath) || !File.Exists(settings.CodexPath)) throw new InvalidOperationException("Detect or select PowerShell 7.7+ and Codex first.");
        if (settings.UseMxcSandbox) arguments = ["-c", "windows.sandbox=\"mxc\"", .. arguments];
        var command = "& " + QuotePs(settings.CodexPath) + " " + string.Join(" ", arguments.Select(QuotePs)) + "; exit $LASTEXITCODE";
        var info = StartInfo(settings.PowerShellPath, "-NoLogo", "-NoProfile", "-Command", command);
        info.CreateNoWindow = !terminal;
        info.WorkingDirectory = settings.WorkingDirectory;
        info.Environment["CODEX_HOME"] = settings.CodexHome;
        // Authentication must come from the selected Codex home, unless the user explicitly supplies a vault key.
        info.Environment.Remove("OPENAI_API_KEY"); info.Environment.Remove("CODEX_API_KEY"); info.Environment.Remove("CODEX_ACCESS_TOKEN");
        return info;
    }
    public static ProcessStartInfo Terminal(Settings settings, bool fullAccess)
    {
        settings.Validate();
        var args = new List<string> { "--sandbox", fullAccess ? "danger-full-access" : "workspace-write", "--ask-for-approval", "on-request", "--cd", settings.WorkingDirectory };
        if (settings.NoAlternateScreen) args.Add("--no-alt-screen");
        if (settings.Model.Length > 0) args.AddRange(["--model", settings.Model]);
        if (settings.CodexProfile.Length > 0) args.AddRange(["--profile", settings.CodexProfile]);
        return Codex(settings, true, args.ToArray());
    }
}
