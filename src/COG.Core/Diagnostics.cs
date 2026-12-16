using System.Text.Json;

namespace Cog;

public enum DiagnosticCategory { Application, Codex, PowerShell, Browser, Authentication, Github, Vault, System, Recovery, Settings }
public enum DiagnosticOutcome { Started, Ready, NeedsAttention, Completed, Failed, Cancelled, RolledBack, Cleared, ConfigurationChanged }
public sealed record DiagnosticEvent(DateTimeOffset Timestamp, DiagnosticCategory Category, DiagnosticOutcome Outcome);

// Deliberately accepts only enums. Paths, CLI output and user-entered text cannot reach persistent history.
public sealed class DiagnosticHistory(string root)
{
    public const int Limit = 200;
    private readonly object gate = new();
    public string FilePath => Path.Combine(root, "diagnostics.json");
    public IReadOnlyList<DiagnosticEvent> Read()
    {
        lock (gate)
        {
            if (!File.Exists(FilePath)) return [];
            if (new FileInfo(FilePath).Length > 128_000) throw new InvalidDataException("Diagnostic history is too large.");
            return (JsonSerializer.Deserialize<List<DiagnosticEvent>>(File.ReadAllBytes(FilePath)) ?? []).TakeLast(Limit).ToArray();
        }
    }
    public void Add(DiagnosticCategory category, DiagnosticOutcome outcome)
    {
        lock (gate)
        {
            var entries = Read().Append(new DiagnosticEvent(DateTimeOffset.UtcNow, category, outcome)).TakeLast(Limit);
            LocalData.SecureDirectory(root);
            LocalData.AtomicWrite(FilePath, JsonSerializer.SerializeToUtf8Bytes(entries));
        }
    }
    public void Clear() { lock (gate) { if (File.Exists(FilePath)) File.Delete(FilePath); } }
    public string Export(IEnumerable<HealthFinding> findings) => JsonSerializer.Serialize(new
    {
        version = "3.0.0", generatedUtc = DateTimeOffset.UtcNow,
        events = Read(), checks = findings.Select(f => new { category = f.Category.ToString(), status = f.Status.ToString(), check = f.Check.ToString(), recovery = f.Recovery?.ToString() })
    }, new JsonSerializerOptions { WriteIndented = true });
}
