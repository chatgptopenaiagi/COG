using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Cog;

public enum ConfigurationChangeState { Baseline, Unchanged, Changed, Unavailable }
public sealed record ConfigurationObservation(ConfigurationChangeState State, IReadOnlyList<string> Keys, bool PresentationOnly = false)
{
    public string Explain() => State switch
    {
        ConfigurationChangeState.Baseline => "Configuration fingerprint captured for this COG session. Earlier changes cannot be inferred without a baseline.",
        ConfigurationChangeState.Unchanged => "Codex configuration matches this COG session's initial fingerprint.",
        ConfigurationChangeState.Unavailable => "Configuration could not be compared safely. No corruption or successful preservation is inferred. Check file access and official CLI status before considering recovery.",
        _ => "CONFIGURATION CHANGED. Compared with this COG session's first check: " + string.Join(", ", Keys) + ". " +
             (PresentationOnly ? "Only recognized terminal presentation settings changed; model-availability counters control startup tooltips. No repair is required solely for this observation. " : "These changes may affect Codex behavior. A hash change alone does not establish corruption or a functional failure. ") +
             "Review the separate authentication and workspace checks. If a problem is demonstrated, inspect /debug-config in Codex and review an authorized recovery plan first. COG has left config.toml untouched."
    };
}

// Read-only, bounded, in-memory fingerprints. Never retain configuration values, arbitrary keys,
// project paths, auth files or a plaintext configuration backup. This is not a general TOML parser.
public sealed class ConfigurationChangeTracker
{
    private sealed record Fingerprint(string Full, Dictionary<string, string> Fields, string Other);
    private string? selectedHome;
    private Fingerprint? baseline;
    private static readonly HashSet<string> Allowed = ["model", "model_reasoning_effort", "sandbox_mode", "approval_policy", "cli_auth_credentials_store", "windows.sandbox", "tui.screen_reader_detection_done"];
    public ConfigurationObservation Observe(string home)
    {
        try
        {
            string resolved = Path.GetFullPath(home);
            var current = Capture(Path.Combine(resolved, "config.toml"));
            if (!string.Equals(selectedHome, resolved, StringComparison.OrdinalIgnoreCase) || baseline is null)
            { selectedHome = resolved; baseline = current; return new(ConfigurationChangeState.Baseline, []); }
            if (baseline.Full == current.Full) return new(ConfigurationChangeState.Unchanged, []);
            var keys = baseline.Fields.Keys.Union(current.Fields.Keys).Where(key => baseline.Fields.GetValueOrDefault(key) != current.Fields.GetValueOrDefault(key)).Order().ToList();
            if (baseline.Other != current.Other) keys.Add("other content or formatting (private keys and values withheld)");
            if (keys.Count == 0) keys.Add("file presence, encoding or line endings");
            bool presentation = keys.All(k => k is "tui.model_availability_nux" or "tui.screen_reader_detection_done");
            return new(ConfigurationChangeState.Changed, keys, presentation);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return new(ConfigurationChangeState.Unavailable, []); }
    }
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static Fingerprint Capture(string path)
    {
        byte[] bytes;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > 256_000) throw new InvalidDataException("Configuration comparison size limit.");
            using var memory = new MemoryStream(); var buffer = new byte[4096]; int count;
            while ((count = file.Read(buffer)) != 0) { if (memory.Length + count > 256_000) throw new InvalidDataException("Configuration comparison size limit."); memory.Write(buffer, 0, count); }
            bytes = memory.ToArray();
        }
        catch (FileNotFoundException) { return new("missing", [], "missing"); }
        catch (DirectoryNotFoundException) { return new("missing", [], "missing"); }
        string section = ""; var fields = new Dictionary<string, StringBuilder>(); var other = new StringBuilder();
        foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n'))
        {
            var table = Regex.Match(line.Trim(), @"^\[([a-z_]+(?:\.[a-z_]+)*)\]$");
            if (line.TrimStart().StartsWith('[')) section = table.Success ? table.Groups[1].Value : "<private-or-unknown>";
            var assignment = Regex.Match(line, @"^\s*([a-z_]+)\s*=");
            string key = assignment.Success ? (section.Length == 0 ? "" : section + ".") + assignment.Groups[1].Value : "";
            if (section == "tui.model_availability_nux" && Regex.IsMatch(line, "^\\s*(?:\"[a-zA-Z0-9_.-]+\"|[a-zA-Z0-9_-]+)\\s*=\\s*[0-9]+\\s*$")) key = section;
            if (Allowed.Contains(key) || key == "tui.model_availability_nux")
            { if (!fields.TryGetValue(key, out var value)) fields[key] = value = new StringBuilder(); value.AppendLine(line); }
            else other.AppendLine(line);
        }
        return new(Convert.ToHexString(SHA256.HashData(bytes)), fields.ToDictionary(f => f.Key, f => Hash(f.Value.ToString())), Hash(other.ToString()));
    }
}
