using System.Text.RegularExpressions;

namespace Cog;

public enum WorkspacePermission { Unknown, ReadOnly, WorkspaceWrite, FullAccess }
public enum WorkspaceProbeOutcome { Verified, WindowsWriteDenied, BackendUnavailable, TimedOut, FileMissingOrIncorrect }
public static class WorkspacePermissions
{
    public static WorkspacePermission ParseContext(CommandResult result)
    {
        if (result.ExitCode != 0 || result.TimedOut) return WorkspacePermission.Unknown;
        var matches = Regex.Matches(result.Output, "sandbox_mode` is `(read-only|workspace-write|danger-full-access)`");
        if (matches.Count != 1) return WorkspacePermission.Unknown;
        return matches[0].Groups[1].Value switch { "read-only" => WorkspacePermission.ReadOnly, "workspace-write" => WorkspacePermission.WorkspaceWrite, "danger-full-access" => WorkspacePermission.FullAccess, _ => WorkspacePermission.Unknown };
    }
    public static async Task<WorkspacePermission> Inspect(Settings settings, CancellationToken token = default) => ParseContext(await Processes.Run(
        Processes.Codex(settings, false, [..Backend(settings), "--config", "sandbox_mode=workspace-write", "debug", "prompt-input", "COG local permission context check"]), 8, token));
    private static string[] Backend(Settings settings) => settings.UseMxcSandbox ? ["--config","windows.sandbox=mxc"] : [];
    // This is the target of one explicit sandbox write test, never a new
    // default terminal. MXC refuses packaged MSIX applications as targets.
    public static string ProbeShell(Settings s) =>
        string.IsNullOrEmpty(s.PowerShellPath) || s.PowerShellPath.Contains(@"\WindowsApps\",StringComparison.OrdinalIgnoreCase)
            ? Processes.WindowsPowerShell : s.PowerShellPath;
    // Explicit recovery verification only. Passive Guardian checks do not create files or contact a model.
    public static async Task<WorkspaceProbeOutcome> VerifyMxc(Settings selected, CancellationToken token = default)
    {
        if (!selected.UseMxcSandbox) return WorkspaceProbeOutcome.BackendUnavailable;
        var settings = selected.Snapshot();
        string parent = Path.GetFullPath(settings.WorkingDirectory);
        string scratch = Path.Combine(parent, ".cog-permission-check-" + Guid.NewGuid().ToString("N"));
        string ordinary = Path.Combine(scratch, "windows-write.txt"), target = Path.Combine(scratch, "codex-write.txt");
        const string expected = "COG_PERMISSION_WRITE_OK\n";
        try
        {
            try { Directory.CreateDirectory(scratch); File.WriteAllText(ordinary, expected); if (File.ReadAllText(ordinary) != expected) return WorkspaceProbeOutcome.WindowsWriteDenied; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return WorkspaceProbeOutcome.WindowsWriteDenied; }
            settings.WorkingDirectory = scratch;
            string command = "[IO.File]::WriteAllText(" + Processes.QuotePs(target) + ", 'COG_PERMISSION_WRITE_OK' + [char]10)";
            var shell=ProbeShell(settings);
            if(!Discovery.ValidFile(shell))return WorkspaceProbeOutcome.BackendUnavailable;
            var result = await Processes.Run(Processes.Codex(settings, false, [..Backend(settings), "sandbox", "--include-managed-config", "--permission-profile", ":workspace", "--cd", scratch, "--", shell, "-NoProfile", "-Command", command]), 20, token);
            if (result.TimedOut) return WorkspaceProbeOutcome.TimedOut;
            if (result.ExitCode != 0) return WorkspaceProbeOutcome.BackendUnavailable;
            return File.Exists(target) && File.ReadAllText(target) == expected ? WorkspaceProbeOutcome.Verified : WorkspaceProbeOutcome.FileMissingOrIncorrect;
        }
        finally
        {
            // Remove only the two owned fixture files; unexpected contents are never recursively deleted.
            if (Path.GetDirectoryName(scratch)!.Equals(parent, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(scratch).StartsWith(".cog-permission-check-", StringComparison.Ordinal))
            {
                try { if (File.Exists(target)) File.Delete(target); if (File.Exists(ordinary)) File.Delete(ordinary); if (Directory.Exists(scratch) && !Directory.EnumerateFileSystemEntries(scratch).Any()) Directory.Delete(scratch); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
