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
            var stdout = ReadBounded(process.StandardOutput); var stderr = ReadBounded(process.StandardError);
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { try { process.Kill(true); } catch (InvalidOperationException) { } await process.WaitForExitAsync(CancellationToken.None); return new(-1, "", true); }
            return new(process.ExitCode, (await stdout) + "\n" + (await stderr));
        }
        catch (System.ComponentModel.Win32Exception) { return new(-1, ""); }
    }
    private static async Task<string> ReadBounded(StreamReader stream)
    {
        var text = new StringBuilder(); var buffer = new char[2048]; int count;
        while ((count = await stream.ReadAsync(buffer)) > 0) if (text.Length < 65536) text.Append(buffer, 0, Math.Min(count, 65536 - text.Length));
        return text.ToString();
    }
    public static ProcessStartInfo Codex(Settings settings, bool terminal, params string[] arguments)
    {
        if (!File.Exists(settings.PowerShellPath) || !File.Exists(settings.CodexPath)) throw new InvalidOperationException("Detect or select PowerShell 7.7+ and Codex first.");
        var command = "& " + QuotePs(settings.CodexPath) + " " + string.Join(" ", arguments.Select(QuotePs)) + "; exit $LASTEXITCODE";
        var info = StartInfo(settings.PowerShellPath, "-NoLogo", "-NoProfile", "-Command", command);
        info.CreateNoWindow = !terminal;
        info.WorkingDirectory = settings.WorkingDirectory;
        info.Environment["CODEX_HOME"] = settings.CodexHome;
        // Authentication must come from the selected Codex home, unless the user explicitly supplies a vault key.
        info.Environment.Remove("OPENAI_API_KEY"); info.Environment.Remove("CODEX_API_KEY"); info.Environment.Remove("CODEX_ACCESS_TOKEN");
        return info;
    }
    public static ProcessStartInfo Terminal(Settings settings, bool fullAccess) => Codex(settings, true,
        "--sandbox", fullAccess ? "danger-full-access" : "workspace-write", "--ask-for-approval", "on-request", "--cd", settings.WorkingDirectory);
}
