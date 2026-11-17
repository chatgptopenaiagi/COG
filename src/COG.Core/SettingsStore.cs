using System.Security.Cryptography;
using System.Text.Json;

namespace Cog;

public sealed class SettingsStore(string root)
{
    public string FilePath => Path.Combine(root, "settings.json");
    public string BackupDirectory => Path.Combine(root, "settings-backups");
    public string Fingerprint => File.Exists(FilePath) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(FilePath))) : "missing";
    public Settings Load()
    {
        if (!File.Exists(FilePath)) return new();
        if (new FileInfo(FilePath).Length > 64_000) throw new InvalidDataException("Settings are too large.");
        var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(FilePath)) ?? throw new InvalidDataException("Settings are empty.");
        settings.Validate(); return settings;
    }
    public string? Backup()
    {
        if (!File.Exists(FilePath)) return null;
        LocalData.SecureDirectory(BackupDirectory);
        var name = Path.Combine(BackupDirectory, DateTime.UtcNow.ToString("yyyyMMddHHmmssfff") + "-" + Guid.NewGuid().ToString("N") + ".dpapi");
        byte[] plain = File.ReadAllBytes(FilePath);
        try { LocalData.AtomicWrite(name, Dpapi.Protect(plain)); }
        finally { CryptographicOperations.ZeroMemory(plain); }
        foreach (var old in Directory.GetFiles(BackupDirectory, "*.dpapi").OrderDescending().Skip(10)) File.Delete(old);
        return name;
    }
    public IReadOnlyList<string> Backups() => Directory.Exists(BackupDirectory) ? Directory.GetFiles(BackupDirectory, "*.dpapi").OrderDescending().ToArray() : [];
    public void Save(Settings settings)
    {
        settings.Validate(); LocalData.SecureDirectory(root); Backup();
        LocalData.AtomicWrite(FilePath, JsonSerializer.SerializeToUtf8Bytes(settings, new JsonSerializerOptions { WriteIndented = true }));
    }
    public void Restore(string backup, bool authorized, string expectedFingerprint, bool validate = true)
    {
        if (!authorized || expectedFingerprint != Fingerprint) throw new InvalidOperationException("Approval is required and settings must not change during restoration.");
        if (!Backups().Contains(backup, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Select a COG settings backup.");
        byte[] bytes = Dpapi.Unprotect(File.ReadAllBytes(backup));
        try
        {
            if (validate) (JsonSerializer.Deserialize<Settings>(bytes) ?? throw new InvalidDataException()).Validate();
            Backup(); LocalData.AtomicWrite(FilePath, bytes);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}
