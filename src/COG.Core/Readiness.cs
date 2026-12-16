using System.Collections.Concurrent;

namespace Cog;

public enum Instrument { Codex, PowerShell, Terminal, Browser, Authentication, Git, GitHub, Node, Npm, CodexHome, Infrastructure, Guardian, Sessions, Updates, Capabilities }
public enum InstrumentState { NOT_CHECKED, DISCOVERING, AVAILABLE, UNAVAILABLE, AUTH_REQUIRED, DEGRADED, FAILED, CANCELLED }

public sealed record InstrumentStatus(Instrument Instrument, InstrumentState State, string Detail, DateTimeOffset CheckedAt)
{
    public override string ToString() => $"{Instrument,-17} {State,-13}  {Detail}";
}

// A new attempt supersedes only that instrument. Late results, including those
// from non-cancellable OS calls, cannot overwrite a more recent selection.
public sealed class Readiness : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<Instrument, CancellationTokenSource> active = [];
    private readonly ConcurrentDictionary<Instrument, InstrumentStatus> entries = new();
    private bool disposed;
    public event Action<InstrumentStatus>? Changed;
    public InstrumentStatus this[Instrument key] => entries.TryGetValue(key, out var s)
        ? s : new(key, InstrumentState.NOT_CHECKED, "Not checked", default);
    public InstrumentStatus[] Snapshot() => Enum.GetValues<Instrument>().Select(k => this[k]).ToArray();

    public async Task Run<T>(Instrument key, TimeSpan budget, Func<CancellationToken,Task<T>> work,
        Func<T,(InstrumentState State,string Detail)> complete, CancellationToken token = default)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
        lock (gate)
        {
            if (disposed) return;
            if (active.TryGetValue(key, out var old)) old.Cancel();
            active[key] = cancel;
            Publish(InstrumentState.DISCOVERING, "Checking…");
        }
        void Publish(InstrumentState state, string detail)
        {
            var next = new InstrumentStatus(key, state, detail, DateTimeOffset.UtcNow);
            entries[key] = next;
            Changed?.Invoke(next);
        }
        (InstrumentState, string) result;
        deadline.CancelAfter(budget);
        T? value = default;
        bool success = false;
        try
        {
            var task = Task.Run(() => work(deadline.Token), deadline.Token);
            _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            value = await task.WaitAsync(deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            success = true;
            result = default;
        }
        catch (OperationCanceledException) { result = cancel.IsCancellationRequested
            ? (InstrumentState.CANCELLED, "Cancelled. Retry when ready.")
            : (InstrumentState.DEGRADED, "Timed out. Retry this check."); }
        catch (UnauthorizedAccessException) { result = (InstrumentState.FAILED, "Access denied. Check the selected location."); }
        catch (Exception) { result = (InstrumentState.FAILED, "Check failed. Verify the selection and retry."); }
        lock (gate)
        {
            if (disposed || !active.TryGetValue(key, out var current) || current != cancel) return;
            active.Remove(key);
            if (cancel.IsCancellationRequested) result = (InstrumentState.CANCELLED, "Cancelled. Retry when ready.");
            else if (success)
            {
                try { result = complete(value!); }
                catch { result = (InstrumentState.FAILED, "Unexpected response. Refresh this check."); }
            }
            Publish(result.Item1, result.Item2 ?? "Unavailable");
        }
    }
    public void Cancel(Instrument? key = null)
    {
        lock (gate)
            foreach (var item in active.ToArray()) if (key == null || item.Key == key) item.Value.Cancel();
    }
    public void Dispose() { lock (gate) { disposed = true; Cancel(); active.Clear(); } }
}

public sealed record HomeEntry(string Name, string Status, string Description);
public static class CodexDirectory
{
    public static string Default => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    public static string Resolve(string? environmentValue) =>
        string.IsNullOrWhiteSpace(environmentValue) ? Default : environmentValue.Trim();
    public static string Effective => Resolve(Environment.GetEnvironmentVariable("CODEX_HOME"));

    public static HomeEntry[] Inspect(string home)
    {
        // Test the named entries individually. No traversal of history, attachments,
        // credential stores, databases or undocumented session internals.
        (string Name,bool Directory,string Description)[] entries = [
            ("AGENTS.md", false, "Personal instructions"), ("config.toml", false, "Codex preferences"),
            ("skills", true, "Local skill directory"), ("plugins", true, "Plugin directory"),
            ("sessions", true, "Managed by Codex"), ("session_index.jsonl", false, "Presence only"),
            ("instruments", true, "Optional registries"), ("environment-backups", true, "Presence only"),
            ("generated_images", true, "Generated artwork"), ("rules", true, "Command policies"),
            ("attachments", true, "Presence only"), ("memories_v2",true,"Presence only") ];
        return entries.Select(e => new HomeEntry(e.Name,
            (e.Directory ? Directory.Exists(Path.Combine(home,e.Name)) : File.Exists(Path.Combine(home,e.Name)))
                ? "Present" : "Absent or inaccessible", e.Description)).ToArray();
    }
}
