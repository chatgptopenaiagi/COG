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
public enum BrowserKind { Unknown, Edge, Chrome, Chromium, UngoogledChromium, Firefox, Brave, SystemDefault }
public static class Browser
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern uint AssocQueryString(uint flags, uint str, string assoc, string? extra, StringBuilder output, ref uint length);
    public static string DefaultHttps()
    {
        var output=new StringBuilder(4096); uint length=4096;
        return AssocQueryString(0x1000,2,"https",null,output,ref length)==0 ? output.ToString() : "";
    }
    public static BrowserKind Classify(string file,string product,bool confirmed=false) =>
        (Path.GetFileName(file).ToLowerInvariant(),product.ToLowerInvariant()) switch
        {
            ("msedge.exe","microsoft edge")=>BrowserKind.Edge,
            ("chrome.exe","google chrome" or "google chrome beta" or "google chrome canary")=>BrowserKind.Chrome,
            ("chrome.exe" or "chromium.exe","chromium")=>confirmed ? BrowserKind.UngoogledChromium : BrowserKind.Chromium,
            ("chrome.exe" or "chromium.exe","ungoogled chromium" or "ungoogled-chromium")=>BrowserKind.UngoogledChromium,
            ("firefox.exe","firefox" or "mozilla firefox")=>BrowserKind.Firefox,
            ("brave.exe","brave" or "brave browser")=>BrowserKind.Brave,
            _=>BrowserKind.Unknown
        };
    public static BrowserKind Identify(string path,bool confirmed=false)
    {
        if(!Discovery.ValidFile(path)) return BrowserKind.Unknown;
        try
        {
            var kind=Classify(path,FileVersionInfo.GetVersionInfo(path).ProductName??"",confirmed);
            return kind==BrowserKind.Unknown && Discovery.Paths.Equals(path,DefaultHttps()) ? BrowserKind.SystemDefault : kind;
        }
        catch {return BrowserKind.Unknown;}
    }
    public static string Label(BrowserKind kind)=>kind switch
    {
        BrowserKind.Edge=>"Microsoft Edge", BrowserKind.Chrome=>"Google Chrome",
        BrowserKind.UngoogledChromium=>"Ungoogled Chromium", BrowserKind.SystemDefault=>"Windows default browser",
        BrowserKind.Unknown=>"Unavailable", _=>kind.ToString()
    };
    public static bool IsChromium(string path)=>Identify(path) is BrowserKind.Chromium or BrowserKind.UngoogledChromium;
    public static bool Supported(string path)=>Identify(path)!=BrowserKind.Unknown;
    public static bool CanStandardLogin(Settings _) => Discovery.ValidFile(DefaultHttps());
    public static ProcessStartInfo DeviceBrowser(Settings settings,string root)
    {
        var kind=Identify(settings.BrowserPath);
        if (kind==BrowserKind.Unknown) throw new InvalidOperationException("Choose a supported browser or complete device sign-in on another device.");
        if (kind==BrowserKind.SystemDefault) return new ProcessStartInfo(DeviceCodeTerminal.AuthorizationUrl){UseShellExecute=true};
        if (kind==BrowserKind.Firefox) return Processes.StartInfo(settings.BrowserPath,"-new-window",DeviceCodeTerminal.AuthorizationUrl);
        string dir=kind is BrowserKind.Chromium or BrowserKind.UngoogledChromium ? "browser-profile" : "browser-profile-"+kind;
        var profile=Path.Combine(root,dir);
        LocalData.SecureDirectory(profile);
        var info=Processes.StartInfo(settings.BrowserPath,"--user-data-dir="+profile,"--no-first-run","--new-window",DeviceCodeTerminal.AuthorizationUrl);
        info.CreateNoWindow=false; return info;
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
            var info = Processes.Codex(LauncherIdentity.CheckedSelection(settings), false, "login", "--with-api-key");
            info.RedirectStandardInput = true; info.RedirectStandardOutput = true; info.RedirectStandardError = true;
            timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            current = Process.Start(info)!;
            using var children=new ProcessLifetime(current);
            var stdout = current.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token); var stderr = current.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
            await current.StandardInput.WriteLineAsync(readKey().AsMemory(), timeout.Token); current.StandardInput.Close();
            var completion = Task.WhenAll(stdout, stderr, current.WaitForExitAsync(timeout.Token));
            try { await completion.WaitAsync(timeout.Token); }
            catch (OperationCanceledException) { _ = completion.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); throw; }
            return current.ExitCode;
        }
        finally { Cancel(); current?.Dispose(); current = null; timeout?.Dispose(); timeout = null; Interlocked.Exchange(ref active, 0); }
    }
    public async Task<int> StartBrowser(Settings settings, CancellationToken token = default)
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0) throw new InvalidOperationException("A login is already in progress.");
        try
        {
            if (!Browser.CanStandardLogin(settings)) throw new InvalidOperationException("Choose a default browser in Windows or use device sign-in.");
            timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromMinutes(10));
            // External browsers and visible terminals remain user-owned. Stop
            // waiting on cancellation, without killing their process trees.
            using var visible=Process.Start(Processes.Codex(LauncherIdentity.CheckedSelection(settings),true,"login"))!;
            try { await visible.WaitForExitAsync(timeout.Token); return visible.ExitCode; }
            catch (OperationCanceledException) { return -1; }
        }
        finally { timeout?.Dispose(); timeout=null; Interlocked.Exchange(ref active,0); }
    }
    public void Cancel()
    {
        userCancelled=true;
        try { timeout?.Cancel(); } catch(ObjectDisposedException) { }
    }
    public void Dispose() => Cancel();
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
        var gitPath = LauncherIdentity.Known(ToolId.Git); var ghPath = LauncherIdentity.Known(ToolId.GitHub);
        var git = gitPath is null ? new CommandResult(-1, "") : await Processes.Run(Processes.StartInfo(gitPath, "--version"), 3, token);
        var gh = ghPath is null ? new CommandResult(-1, "") : await Processes.Run(Processes.StartInfo(ghPath, "--version"), 3, token);
        var auth = ghPath is null ? new CommandResult(-1, "") : await Processes.Run(Processes.StartInfo(ghPath, "auth", "status", "--hostname", "github.com", "--json", "hosts", "--jq", "[.hosts[\"github.com\"][] | {active, login, state}]"), 15, token);
        var parsed = ParseAuth(auth);
        return new(git.ExitCode == 0 ? Discovery.ParseVersion(git.Output).ToString() : "Missing", gh.ExitCode == 0 ? Discovery.ParseVersion(gh.Output).ToString() : "Missing", parsed.Account, parsed.Authenticated);
    }
}

