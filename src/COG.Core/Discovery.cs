using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Cog;

public sealed record Installation(string Path, string Version, bool Eligible)
{
    public override string ToString() => $"{Version}  —  {Path}{(Eligible ? "" : " (unsupported)")}";
}
public static class Discovery
{
    public static IEnumerable<string> OnPath(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            string path;
            try { path = Path.GetFullPath(Path.Combine(dir.Trim('"'), name)); } catch { continue; }
            if (File.Exists(path)) yield return path;
        }
    }
    private static IEnumerable<string> Scan(string root, string name)
    {
        if (!Directory.Exists(root)) return [];
        return Directory.EnumerateFiles(root, name, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 10, AttributesToSkip = FileAttributes.ReparsePoint }).Take(16).ToArray();
    }
    public static Version ParseVersion(string text)
    {
        var match = Regex.Match(text, @"\d+\.\d+\.\d+"); return Version.TryParse(match.Value, out var v) ? v : new(0, 0);
    }
    public static async Task<List<Installation>> PowerShell(string manual = "", CancellationToken token = default)
    {
        var paths = OnPath("pwsh.exe").Concat(Scan(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell"), "pwsh.exe"))
            .Concat(Scan(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerShell"), "pwsh.exe"))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe")).Append(manual);
        var result = new List<Installation>();
        foreach (var path in paths.Prepend(manual).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Take(8))
        {
            token.ThrowIfCancellationRequested();
            var version = await Processes.Run(Processes.StartInfo(path, "-NoProfile", "-Command", "$PSVersionTable.PSVersion.ToString()"), 5, token);
            var parsed = ParseVersion(version.Output);
            result.Add(new(path, parsed.ToString(), version.ExitCode == 0 && parsed >= new Version(7, 7)));
        }
        return result.OrderByDescending(x => ParseVersion(x.Version)).ToList();
    }
    public static async Task<List<Installation>> Codex(Settings settings, CancellationToken token = default)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var paths = OnPath("codex.exe").Concat(OnPath("codex.cmd")).Concat(OnPath("codex.ps1"))
            .Concat(Scan(Path.Combine(appData, "npm", "node_modules", "@openai"), "codex.exe"))
            .Concat(Scan(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node_modules", "@openai"), "codex.exe"))
            .Concat(Scan(Path.Combine(user, "scoop", "apps", "codex"), "codex.exe"))
            .Concat(Scan(Path.Combine(user, ".local", "bin"), "codex.exe"))
            .Append(settings.CodexPath);
        var result = new List<Installation>();
        foreach (var path in paths.Prepend(settings.CodexPath).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Take(8))
        {
            var snapshot = new Settings { CodexPath = path, PowerShellPath = settings.PowerShellPath, CodexHome = settings.CodexHome, WorkingDirectory = settings.WorkingDirectory };
            token.ThrowIfCancellationRequested();
            var version = await Processes.Run(Processes.Codex(snapshot, false, "--version"), 5, token);
            var match = Regex.Match(version.Output, @"codex-cli (\d+\.\d+\.\d+[^\s]*)");
            result.Add(new(path, match.Success ? match.Groups[1].Value : "unverified", version.ExitCode == 0 && match.Success));
        }
        return result.OrderByDescending(x => x.Eligible).ThenByDescending(x => ParseVersion(x.Version)).ThenByDescending(x => x.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).ToList();
    }
    public static List<string> Browsers()
    {
        var paths = new List<string>();
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            foreach (var name in new[] { "Chromium", "Ungoogled Chromium", "ungoogled-chromium" }) paths.AddRange(Scan(Path.Combine(root, name), "chrome.exe"));
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var uninstall = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            foreach (var key in uninstall?.GetSubKeyNames() ?? [])
            {
                using var entry = uninstall!.OpenSubKey(key);
                if ((entry?.GetValue("DisplayName") as string)?.Contains("Chromium", StringComparison.OrdinalIgnoreCase) == true && entry?.GetValue("InstallLocation") is string location)
                    paths.AddRange(Scan(location, "chrome.exe"));
            }
        }
        return paths.Where(Browser.IsChromium).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
