using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Cog;

public static class LocalData
{
    private static string? profile;
    public static bool PrivateTools {get;private set;}
    public static void SelectPrivateTools()=>PrivateTools=true;
    public static string Root => profile ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "COG");
    public static void SelectProfile(string path)
    {
        if (!Path.IsPathFullyQualified(path)) throw new InvalidOperationException("An absolute application profile is required.");
        profile = Path.GetFullPath(path);
    }
    public static void SecureDirectory(string path)
    {
        // A custom --profile can point at an existing user-owned directory.
        // Do not change unrelated ACLs, including on an existing browser profile.
        if (Directory.Exists(path)) return;
        Directory.CreateDirectory(path);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(path).SetAccessControl(security);
    }
    public static void AtomicWrite(string path, byte[] data)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, data); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

public sealed class Settings
{
    public int SchemaVersion { get; set; } = 3;
    public string CodexPath { get; set; } = "";
    public string PowerShellPath { get; set; } = "";
    public string BrowserPath { get; set; } = "";
    public bool UngoogledConfirmed { get; set; }
    public string CodexHome { get; set; } = CodexDirectory.Effective;
    public bool FollowHome { get; set; }
    public string WorkingDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public int PollSeconds { get; set; } = 120;
    public bool MonitorEnabled { get; set; }
    public bool ExpertMode { get; set; }
    public bool DarkTheme { get; set; } = true;
    public bool NoAlternateScreen { get; set; }
    public bool UseMxcSandbox { get; set; }
    public string Model { get; set; } = "";
    public string CodexProfile { get; set; } = "";
    public string Reasoning { get; set; } = "";
    public string TerminalHost { get; set; } = "Automatic";
    // Resolved from a reviewed activation or a verified installation. Never accept
    // an executable override from an imported settings file.
    [System.Text.Json.Serialization.JsonIgnore] public string? LauncherNode { get; set; }
    public Settings Snapshot()
    {
        var copy=JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(this))!;
        copy.LauncherNode=LauncherNode;
        return copy;
    }
    public static Settings Load()
    {
        return new SettingsStore(LocalData.Root).Load();
    }
    public void Save()
    {
        new SettingsStore(LocalData.Root).Save(this);
    }
    public void Validate(bool requireProject=true)
    {
        if (PollSeconds is < 30 or > 3600) throw new InvalidOperationException("Status interval must be 30–3600 seconds.");
        if (!Path.IsPathFullyQualified(WorkingDirectory) || (requireProject && !Directory.Exists(WorkingDirectory)) || !Path.IsPathFullyQualified(CodexHome)) throw new InvalidOperationException("Select an existing working directory and an absolute Codex home.");
        if (SchemaVersion != 3 || !Enum.TryParse<HostMode>(TerminalHost, out var host) || !Enum.IsDefined(host))
            throw new InvalidOperationException("Unsupported COG settings or terminal.");
        foreach (var path in new[] { CodexPath, BrowserPath, PowerShellPath })
            if (path.Length > 0 && !Path.IsPathFullyQualified(path)) throw new InvalidOperationException("Tool paths must be absolute.");
        if (Reasoning.Length > 0 && !LaunchPlan.Identifier(Reasoning)) throw new InvalidOperationException("Invalid reasoning choice.");
        if ((Model.Length>0 && !LaunchPlan.Identifier(Model,true)) || (CodexProfile.Length>0 && !LaunchPlan.Identifier(CodexProfile)))
            throw new InvalidOperationException("Model and profile must be short identifiers, without spaces or shell expressions.");
    }
}

public enum Activity { Started, Refreshed, SettingsSaved, LoginStarted, LoginFinished, LoginCancelled, TerminalOpened, VaultSaved, VaultRevealed, VaultCopied, VaultDeleted, OperationFailed }
public sealed class ActivityLog(string root)
{
    public string FilePath => Path.Combine(root, "activity.log");
    public void Write(Activity activity)
    {
        LocalData.SecureDirectory(root);
        if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 256_000) File.Move(FilePath, FilePath + ".1", true);
        File.AppendAllText(FilePath, $"{DateTimeOffset.UtcNow:O} {activity}\n");
    }
}

public static class Dpapi
{
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Length; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CryptProtectData(ref Blob input, string description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr ptr);
    public static byte[] Protect(byte[] data) => Transform(data, true);
    public static byte[] Unprotect(byte[] data) => Transform(data, false);
    private static byte[] Transform(byte[] data, bool protect)
    {
        var input = new Blob { Length = data.Length, Data = Marshal.AllocHGlobal(data.Length) };
        Blob output = default;
        try
        {
            Marshal.Copy(data, 0, input.Data, data.Length);
            bool ok = protect ? CryptProtectData(ref input, "COG vault v1", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!ok) throw new CryptographicException("Windows could not unlock this vault for the current user.");
            var result = new byte[output.Length]; Marshal.Copy(output.Data, result, 0, result.Length); return result;
        }
        finally
        {
            for (int i = 0; i < input.Length; i++) Marshal.WriteByte(input.Data, i, 0);
            Marshal.FreeHGlobal(input.Data);
            if (output.Data != IntPtr.Zero) { for (int i = 0; i < output.Length; i++) Marshal.WriteByte(output.Data, i, 0); LocalFree(output.Data); }
        }
    }
}
public enum CredentialKind { OpenAiApiKey, ThirdPartyApiKey, ServicePassword, ServiceConfiguration }
public sealed record Credential(Guid Id, string Label, string Username, CredentialKind Kind, string Secret)
{
    public override string ToString() => "Protected credential ("+Kind+")";
}
public sealed record CredentialInfo(Guid Id, string Label, string Username, CredentialKind Kind)
{
    public override string ToString() => $"{Label}  ·  {Kind}  ·  {Username}";
}
public sealed class Vault(string root)
{
    public string FilePath => Path.Combine(root, "vault.dpapi");
    private static List<Credential> Decode(byte[] plaintext)
    {
        var records=JsonSerializer.Deserialize<List<Credential>>(plaintext)??throw new CryptographicException("Invalid vault.");
        if(records.Any(record=>record==null || record.Id==Guid.Empty || !Enum.IsDefined(record.Kind) ||
            string.IsNullOrWhiteSpace(record.Label) || record.Username==null || string.IsNullOrWhiteSpace(record.Secret)) ||
            records.Select(r=>r.Id).Distinct().Count()!=records.Count)throw new CryptographicException("Invalid vault entries.");
        return records;
    }
    private List<Credential> Read()
    {
        if (!File.Exists(FilePath)) return [];
        byte[] plaintext = Dpapi.Unprotect(File.ReadAllBytes(FilePath));
        try { return Decode(plaintext); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }
    private void Write(List<Credential> entries)
    {
        LocalData.SecureDirectory(root);
        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(entries);
        try { LocalData.AtomicWrite(FilePath, Dpapi.Protect(plaintext)); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }
    public List<CredentialInfo> List() => Read().Select(e => new CredentialInfo(e.Id, e.Label, e.Username, e.Kind)).ToList();
    public string Reveal(Guid id) => Read().Single(e => e.Id == id).Secret;
    public void Save(Credential entry)
    {
        if (entry.Id==Guid.Empty || !Enum.IsDefined(entry.Kind) || string.IsNullOrWhiteSpace(entry.Label) || string.IsNullOrWhiteSpace(entry.Secret)) throw new InvalidOperationException("A service label and secret are required.");
        if (entry.Label.Length > 120 || entry.Username.Length > 200 || entry.Secret.Length > 16384) throw new InvalidOperationException("Credential exceeds the size limit.");
        if (entry.Kind == CredentialKind.ServicePassword && (entry.Label.Contains("chatgpt", StringComparison.OrdinalIgnoreCase) || entry.Label.Contains("openai", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("ChatGPT passwords are not supported. Use official browser login.");
        var entries = Read(); entries.RemoveAll(e => e.Id == entry.Id); entries.Add(entry); Write(entries);
    }
    public void Delete(Guid id) { var entries = Read(); entries.RemoveAll(e => e.Id == id); Write(entries); }
    public void Backup(string destination, bool authorized)
    {
        if (!authorized) throw new InvalidOperationException("Explicit backup approval is required.");
        _ = Read();
        if (Path.GetFullPath(destination).Equals(Path.GetFullPath(FilePath), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Choose a separate backup file.");
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
        output.Write(File.ReadAllBytes(FilePath));
    }
    public void Restore(string source, bool authorized)
    {
        if (!authorized) throw new InvalidOperationException("Explicit restore approval is required.");
        byte[] encrypted = File.ReadAllBytes(source);
        byte[] plain = Dpapi.Unprotect(encrypted);
        try { _=Decode(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
        LocalData.SecureDirectory(root);
        if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".before-restore-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff") + "-" + Guid.NewGuid().ToString("N"));
        LocalData.AtomicWrite(FilePath, encrypted);
    }
}
