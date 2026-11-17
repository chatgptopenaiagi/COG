using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Cog;

// Stateful across reads: escape sequences and codes can span stdout/stderr chunks.
public sealed class AnsiCleaner
{
    private enum Mode { Text, Escape, Csi, String, StringEscape }
    private Mode mode;
    public string Feed(ReadOnlySpan<char> input)
    {
        var clean = new StringBuilder();
        foreach (char c in input)
        {
            switch (mode)
            {
                case Mode.Text:
                    if (c == '\x1b') mode = Mode.Escape;
                    else if (c == '\x9b') mode = Mode.Csi;
                    else if (c is '\x9d' or '\x90' or '\x98' or '\x9e' or '\x9f') mode = Mode.String;
                    else if (c is '\r' or '\n' or '\t' || !char.IsControl(c)) clean.Append(c);
                    break;
                case Mode.Escape:
                    mode = c == '[' ? Mode.Csi : c is ']' or 'P' or 'X' or '^' or '_' ? Mode.String : Mode.Text;
                    break;
                case Mode.Csi:
                    if (c is >= '\x40' and <= '\x7e') mode = Mode.Text;
                    break;
                case Mode.String:
                    if (c is '\a' or '\x9c') mode = Mode.Text;
                    else if (c == '\x1b') mode = Mode.StringEscape;
                    break;
                case Mode.StringEscape:
                    mode = c == '\\' ? Mode.Text : c == '\x1b' ? Mode.StringEscape : Mode.String;
                    break;
            }
        }
        return clean.ToString();
    }
}

public sealed class DeviceOutputParser
{
    private readonly AnsiCleaner cleaner = new();
    private readonly StringBuilder line = new();
    private bool oversized;
    private static readonly Regex CodeLine = new(@"^\s*(?:(?i:(?:your\s+)?(?:(?:device|authorization|one.time)\s+)?code)\s*:\s*)?(?<code>[A-Z0-9]{4}-[A-Z0-9]{5}|[A-Z0-9]{9})\s*$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Expiry = new(@"expire(?:s)?\s+in\s+(?<n>\d{1,3})\s*(?<unit>seconds?|minutes?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    public string? Code { get; private set; }
    public TimeSpan? Lifetime { get; private set; }
    public bool Expired { get; private set; }
    public static bool IsCode(string? code) => code is not null && Regex.IsMatch(code, @"\A(?:[A-Z0-9]{4}-[A-Z0-9]{5}|[A-Z0-9]{9})\z", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    public void Feed(ReadOnlySpan<char> input)
    {
        foreach (char c in cleaner.Feed(input))
        {
            if (c is '\r' or '\n') { if (!oversized) ParseLine(); line.Clear(); oversized = false; }
            else if (line.Length < 4096 && !oversized) line.Append(c);
            else { line.Clear(); oversized = true; }
        }
    }
    public void Finish() { if (!oversized) ParseLine(); line.Clear(); }
    private void ParseLine()
    {
        string text = line.ToString();
        var match = CodeLine.Match(text);
        // A code must be a stand-alone value or an explicitly labeled code, never a URL/token substring.
        if (Code is null && match.Success) Code = match.Groups["code"].Value;
        var expiry = Expiry.Match(text);
        if (expiry.Success && int.TryParse(expiry.Groups["n"].Value, out int n) && n > 0)
            Lifetime = TimeSpan.FromSeconds(Math.Min(900, n * (expiry.Groups["unit"].Value.StartsWith("minute", StringComparison.OrdinalIgnoreCase) ? 60 : 1)));
        if (Regex.IsMatch(text, @"\b(expired|expired_token|code_expired)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100))) Expired = true;
    }
    public void Clear() { Code = null; line.Clear(); }
}

public enum DeviceLoginState { Checking, StartingLogin, WaitingForHumanAuthorization, VerifyingLogin, Authenticated, AlreadyAuthenticated, Cancelled, Expired, Failed, NotLoggedIn, WaitingForCode, CodeReady,
    Starting = StartingLogin, AwaitingAuthorization = WaitingForHumanAuthorization, Verifying = VerifyingLogin, Succeeded = Authenticated }
// Classes deliberately have no generated ToString containing temporary codes.
public sealed class DeviceLoginUpdate(DeviceLoginState state, string? code = null, DateTimeOffset? expiresAt = null)
{
    public DeviceLoginState State { get; } = state;
    public string? Code { get; } = code;
    public DateTimeOffset? ExpiresAt { get; } = expiresAt;
}
public sealed record DeviceLoginResult(DeviceLoginState State, AuthState Authentication, int? LoginExitCode, int? StatusExitCode);

public sealed partial class LoginCoordinator
{
    private volatile bool userCancelled;
    public async Task<DeviceLoginResult> StartDevice(Settings source, IProgress<DeviceLoginUpdate>? progress = null,
        bool fileCredentials = false, CancellationToken token = default, TimeSpan? maximumDuration = null)
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0) throw new InvalidOperationException("A login is already in progress.");
        // Freeze the context for login and verification even if the caller changes its Settings object.
        var settings = new Settings { CodexPath = source.CodexPath, PowerShellPath = source.PowerShellPath,
            CodexHome = source.CodexHome, WorkingDirectory = source.WorkingDirectory,
            BrowserPath = source.BrowserPath, UngoogledConfirmed = source.UngoogledConfirmed };
        var stdoutParser = new DeviceOutputParser(); var stderrParser = new DeviceOutputParser();
        var sync = new object(); string? currentCode = null; bool finished = false; bool formatTimeout = false;
        using var codeDeadline = new Timer(_ => { lock (sync) { if (!finished && currentCode is null) { formatTimeout = true; timeout?.Cancel(); } } }, null, Timeout.Infinite, Timeout.Infinite);
        DateTimeOffset expiresAt = DateTimeOffset.UtcNow.Add(maximumDuration ?? TimeSpan.FromMinutes(15));
        int? loginExit = null; int? statusExit = null;
        userCancelled = false;
        void Report(DeviceLoginState state, string? code = null) => progress?.Report(new(state, code, code is null ? null : expiresAt));
        DeviceLoginResult Result(DeviceLoginState state, AuthState auth = AuthState.Error) { lock (sync) { finished = true; Report(state); } return new(state, auth, loginExit, statusExit); }
        string[] Arguments(params string[] args) => fileCredentials ? ["-c", "cli_auth_credentials_store=\"file\"", .. args] : args;
        async Task Read(StreamReader reader, DeviceOutputParser parser, CancellationToken cancellation)
        {
            var buffer = new char[2048]; int count;
            while ((count = await reader.ReadAsync(buffer.AsMemory(), cancellation)) > 0)
            {
                lock (sync)
                {
                    if (finished) continue;
                    parser.Feed(buffer.AsSpan(0, count));
                    if (parser.Lifetime is { } lifetime)
                    {
                        var deadline = DateTimeOffset.UtcNow.Add(lifetime);
                        if (deadline < expiresAt) { expiresAt = deadline; timeout!.CancelAfter(lifetime); if (currentCode is not null) Report(DeviceLoginState.AwaitingAuthorization, currentCode); }
                    }
                    if (parser.Expired) timeout!.Cancel();
                    if (currentCode is null && parser.Code is { } code)
                    {
                        currentCode = code;
                        codeDeadline.Change(Timeout.Infinite, Timeout.Infinite);
                        Report(DeviceLoginState.CodeReady, code);
                        Report(DeviceLoginState.AwaitingAuthorization, code);
                    }
                }
            }
            // An unterminated final line can contain an expiry; never present a code after the process ends.
            lock (sync) parser.Finish();
        }
        try
        {
            if (!Path.IsPathFullyQualified(settings.CodexHome)) throw new InvalidOperationException();
            settings.CodexHome = Path.GetFullPath(settings.CodexHome);
            timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(maximumDuration ?? TimeSpan.FromMinutes(15));
            Report(DeviceLoginState.Checking);
            var initial = await Processes.Run(Processes.Codex(settings, false, Arguments("login", "status")), 15, timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            var initialAuth = AuthStatus.Parse(initial);
            if (initialAuth.State == AuthState.ChatGpt) { statusExit = initial.ExitCode; return Result(DeviceLoginState.AlreadyAuthenticated, AuthState.ChatGpt); }
            if (initialAuth.State == AuthState.Error) { statusExit = initial.ExitCode; return Result(DeviceLoginState.Failed); }
            Report(DeviceLoginState.NotLoggedIn);
            Report(DeviceLoginState.Starting);
            var info = Processes.Codex(settings, false, Arguments("login", "--device-auth"));
            info.Environment["NO_COLOR"] = "1"; info.Environment["TERM"] = "dumb";
            info.RedirectStandardOutput = true; info.RedirectStandardError = true;
            current = Process.Start(info) ?? throw new InvalidOperationException();
            using var children = new ProcessLifetime(current);
            Report(DeviceLoginState.WaitingForCode);
            codeDeadline.Change(TimeSpan.FromSeconds(45), Timeout.InfiniteTimeSpan);
            var completion = Task.WhenAll(Read(current.StandardOutput, stdoutParser, timeout.Token), Read(current.StandardError, stderrParser, timeout.Token), current.WaitForExitAsync(timeout.Token));
            try { await completion.WaitAsync(timeout.Token); }
            catch (OperationCanceledException) { _ = completion.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); throw; }
            loginExit = current.ExitCode;
            if (stdoutParser.Expired || stderrParser.Expired) return Result(DeviceLoginState.Expired);
            if (loginExit != 0) return Result(DeviceLoginState.Failed);
            Report(DeviceLoginState.Verifying); // Clears the dialog/clipboard/terminal code before verification.
            var verified = await Processes.Run(Processes.Codex(settings, false, Arguments("login", "status")), 15, timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            statusExit = verified.ExitCode;
            var auth = AuthStatus.Parse(verified);
            return Result(auth.State == AuthState.ChatGpt ? DeviceLoginState.Succeeded : DeviceLoginState.Failed, auth.State);
        }
        catch (OperationCanceledException) { return Result(userCancelled || token.IsCancellationRequested ? DeviceLoginState.Cancelled : formatTimeout ? DeviceLoginState.Failed : DeviceLoginState.Expired); }
        catch { return Result(DeviceLoginState.Failed); } // Never propagate secret-bearing CLI output or exception text.
        finally
        {
            KillCurrent(); current?.Dispose(); current = null;
            timeout?.Dispose(); timeout = null;
            lock (sync) { finished = true; currentCode = null; stdoutParser.Clear(); stderrParser.Clear(); }
            Interlocked.Exchange(ref active, 0);
        }
    }
}
