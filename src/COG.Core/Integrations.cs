using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace Cog;

public enum AuthState { ChatGpt, ApiKey, Unauthenticated, Error }
public sealed record AuthStatus(AuthState State, string Message)
{
    public static AuthStatus Parse(CommandResult result)
    {
        if (result.TimedOut) return new(AuthState.Error, "Status check timed out");
        if (result.ExitCode == 0 && result.Output.Contains("Logged in using ChatGPT", StringComparison.OrdinalIgnoreCase)) return new(AuthState.ChatGpt, "Authenticated with ChatGPT");
        if (result.ExitCode == 0 && result.Output.Contains("Logged in using an API key", StringComparison.OrdinalIgnoreCase)) return new(AuthState.ApiKey, "Authenticated with an API key · ChatGPT login inactive");
        if (result.ExitCode != 0 && result.Output.Trim().Equals("Not logged in", StringComparison.OrdinalIgnoreCase)) return new(AuthState.Unauthenticated, "CODEX LOGIN REQUIRED");
        return new(AuthState.Error, "Authentication status unavailable · inspect Codex in a terminal");
    }
}
public static class Browser
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern uint AssocQueryString(uint flags, uint str, string assoc, string? extra, StringBuilder output, ref uint length);
    public static bool IsChromium(string path)
    {
        if (!File.Exists(path) || !Path.GetFileName(path).Equals("chrome.exe", StringComparison.OrdinalIgnoreCase)) return false;
        return FileVersionInfo.GetVersionInfo(path).ProductName?.Equals("Chromium", StringComparison.OrdinalIgnoreCase) == true;
    }
    public static string DefaultHttps()
    {
        var output = new StringBuilder(4096); uint length = 4096;
        return AssocQueryString(0x1000, 2, "https", null, output, ref length) == 0 ? output.ToString() : "";
    }
    public static bool CanStandardLogin(Settings settings) => IsChromium(settings.BrowserPath) && settings.UngoogledConfirmed &&
        string.Equals(Path.GetFullPath(settings.BrowserPath), DefaultHttps(), StringComparison.OrdinalIgnoreCase);
    public static ProcessStartInfo DeviceBrowser(Settings settings, string root)
    {
        if (!IsChromium(settings.BrowserPath) || !settings.UngoogledConfirmed) throw new InvalidOperationException("Select Chromium and confirm that it is your Ungoogled Chromium build.");
        var profile = Path.Combine(root, "browser-profile"); LocalData.SecureDirectory(profile);
        var info = Processes.StartInfo(settings.BrowserPath, "--user-data-dir=" + profile, "--no-first-run", "--new-window", "https://auth.openai.com/codex/device");
        info.CreateNoWindow = false; return info;
    }
}
public sealed partial class LoginCoordinator : IDisposable
{
    private Process? current;
    private CancellationTokenSource? timeout;
    private int active;
    public bool IsActive => Volatile.Read(ref active) != 0;
    public async Task<int> UseApiKey(Settings settings, Func<string> readKey)
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0) throw new InvalidOperationException("A login is already in progress.");
        try
        {
            var info = Processes.Codex(settings, false, "login", "--with-api-key");
            info.RedirectStandardInput = true; info.RedirectStandardOutput = true; info.RedirectStandardError = true;
            timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            current = Process.Start(info)!;
            var stdout = current.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token); var stderr = current.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
            await current.StandardInput.WriteLineAsync(readKey().AsMemory(), timeout.Token); current.StandardInput.Close();
            var completion = Task.WhenAll(stdout, stderr, current.WaitForExitAsync(timeout.Token));
            try { await completion.WaitAsync(timeout.Token); }
            catch (OperationCanceledException) { _ = completion.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); throw; }
            return current.ExitCode;
        }
        finally { Cancel(); current?.Dispose(); current = null; timeout?.Dispose(); timeout = null; Interlocked.Exchange(ref active, 0); }
    }
    public async Task<int> Start(Settings settings, bool device, CancellationToken token = default)
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0) throw new InvalidOperationException("A login is already in progress.");
        try
        {
            if (!device && !Browser.CanStandardLogin(settings)) throw new InvalidOperationException("Standard login requires the selected Chromium to be Windows' HTTPS default. Use device login for an isolated profile.");
            // Build/validate browser arguments before creating a login process.
            var browser = device ? Browser.DeviceBrowser(settings, LocalData.Root) : null;
            timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromMinutes(10));
            current = Process.Start(Processes.Codex(settings, true, device ? ["login", "--device-auth"] : ["login"]))!;
            if (browser is not null) Process.Start(browser)?.Dispose();
            try { await current.WaitForExitAsync(timeout.Token); return current.ExitCode; }
            catch (OperationCanceledException) { Cancel(); return -1; }
        }
        finally { Cancel(); current?.Dispose(); current = null; timeout?.Dispose(); timeout = null; Interlocked.Exchange(ref active, 0); }
    }
    private void KillCurrent() { try { if (current is { HasExited: false }) current.Kill(true); } catch (InvalidOperationException) { } }
    public void Cancel() { userCancelled = true; timeout?.Cancel(); KillCurrent(); }
    public void Dispose() { timeout?.Cancel(); Cancel(); }
}
public sealed record GithubStatus(string GitVersion, string GhVersion, string Account, bool Authenticated);
public static class Github
{
    public static (string Account, bool Authenticated) ParseAuth(CommandResult result)
    {
        if (result.ExitCode != 0 || result.TimedOut) return ("Login required / unavailable", false);
        try
        {
            using var document = JsonDocument.Parse(result.Output);
            var active = document.RootElement.EnumerateArray().Where(a => a.GetProperty("active").GetBoolean()).ToArray();
            if (active.Length != 1) return ("Login required / unavailable", false);
            var login = active[0].GetProperty("login").GetString() ?? "";
            var success = active[0].GetProperty("state").GetString() == "success" && Regex.IsMatch(login, @"\A[a-zA-Z0-9-]+\z");
            return (success ? login : "Login required / unavailable", success);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException) { return ("Login required / unavailable", false); }
    }
    public static async Task<GithubStatus> Check(CancellationToken token = default)
    {
        var gitPath = Discovery.OnPath("git.exe").FirstOrDefault(); var ghPath = Discovery.OnPath("gh.exe").FirstOrDefault();
        var git = gitPath is null ? new CommandResult(-1, "") : await Processes.Run(Processes.StartInfo(gitPath, "--version"), 3, token);
        var gh = ghPath is null ? new CommandResult(-1, "") : await Processes.Run(Processes.StartInfo(ghPath, "--version"), 3, token);
        var auth = ghPath is null ? new CommandResult(-1, "") : await Processes.Run(Processes.StartInfo(ghPath, "auth", "status", "--hostname", "github.com", "--json", "hosts", "--jq", "[.hosts[\"github.com\"][] | {active, login, state}]"), 15, token);
        var parsed = ParseAuth(auth);
        return new(git.ExitCode == 0 ? Discovery.ParseVersion(git.Output).ToString() : "Missing", gh.ExitCode == 0 ? Discovery.ParseVersion(gh.Output).ToString() : "Missing", parsed.Account, parsed.Authenticated);
    }
}

