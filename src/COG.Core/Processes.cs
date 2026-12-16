using System.Diagnostics;
using System.Text;

namespace Cog;

public sealed record CommandResult(int ExitCode, string Output, bool TimedOut = false)
{
    public string StandardOutput { get; init; } = Output;
    public string StandardError { get; init; } = "";
}
public static class Processes
{
    // PowerShell treats all four Unicode single quotation marks as delimiters.
    public static string QuotePs(string value) => "'" + System.Text.RegularExpressions.Regex.Replace(
        value, "['\u2018-\u201b]", "$0$0") + "'";
    public static ProcessStartInfo StartInfo(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }
    public static async Task<CommandResult> Run(ProcessStartInfo info, int seconds = 15, CancellationToken token = default, int limit = 65536, bool includeErrors = true)
    {
        token.ThrowIfCancellationRequested();
        info.RedirectStandardOutput = true; info.RedirectStandardError = true;
        using var process = new Process { StartInfo = info };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            process.Start();
            using var children = new ProcessLifetime(process);
            var stdout = ReadBounded(process.StandardOutput, timeout.Token,limit); var stderr = ReadBounded(process.StandardError, timeout.Token,includeErrors ? 65536 : 0);
            var completion = Task.WhenAll(stdout, stderr, process.WaitForExitAsync(timeout.Token));
            try { await completion.WaitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
                // A detached child may retain a pipe even after its parent exits. The deadline
                // covers stream completion too; never wait indefinitely for inherited handles.
                _ = completion.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return new(-1, "", true);
            }
            return new(process.ExitCode, (await stdout) + "\n" + (await stderr))
            {
                StandardOutput=await stdout,StandardError=await stderr
            };
        }
        catch (IOException) { return new(-1, ""); }
        catch (System.ComponentModel.Win32Exception) { return new(-1, ""); }
        catch (InvalidOperationException) { return new(-1, ""); }
    }
    private static async Task<string> ReadBounded(StreamReader stream, CancellationToken token, int limit)
    {
        var text = new StringBuilder(); var buffer = new char[2048]; int count;
        while ((count = await stream.ReadAsync(buffer.AsMemory(), token)) > 0) if (text.Length < limit) text.Append(buffer, 0, Math.Min(count, limit - text.Length));
        return text.ToString();
    }
    public static string WindowsPowerShell => Path.Combine(Environment.SystemDirectory,"WindowsPowerShell","v1.0","powershell.exe");
    public static string CommandPrompt => Path.Combine(Environment.SystemDirectory, "cmd.exe");
    public static readonly string[] ExcludedKeys = ["OPENAI_API_KEY", "CODEX_API_KEY", "CODEX_ACCESS_TOKEN",
        "NODE_OPTIONS","NODE_PATH","NODE_AUTH_TOKEN","NPM_TOKEN"];
    public static ProcessStartInfo Tool(string path, IReadOnlyList<string> args, string? shell = null, HostMode host = HostMode.Automatic,
        string? selectedNode = null)
    {
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path)) throw new InvalidOperationException("The selected program is missing. Refresh discovery.");
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".js" or ".mjs" or ".cjs")
        {
            if (!Discovery.IsPublicBin(path)) throw new InvalidOperationException("Cannot verify the npm package entry.");
            var node = selectedNode ?? Discovery.NodePath() ?? throw new InvalidOperationException("This npm installation needs Node.js.");
            args = [path, ..args]; path = node; ext = ".exe";
        }
        if (ext is not (".exe" or ".ps1" or ".cmd" or ".bat"))
            throw new InvalidOperationException("Choose a Windows executable, PowerShell script or command launcher.");
        if (ext == ".ps1" || host == HostMode.PowerShell)
        {
            if (host == HostMode.PowerShell && !File.Exists(shell)) throw new InvalidOperationException("Select an available PowerShell first.");
            string engine = File.Exists(shell) ? shell : LauncherIdentity.Known(ToolId.PowerShell) ?? WindowsPowerShell;
            if (ext is ".cmd" or ".bat")
            {
                // PowerShell's legacy cmd argument passing can reinterpret data. Use the same guarded adapter.
                var batch = Batch(path,args);
                var wrapper = StartInfo(engine, "-NoLogo", "-NoProfile", "-Command",
                    "$p = [Diagnostics.ProcessStartInfo]::new(" + QuotePs(CommandPrompt) + ", " + QuotePs(batch.Arguments)
                    + "); $p.UseShellExecute=$false; $c=[Diagnostics.Process]::Start($p); $c.WaitForExit(); exit $c.ExitCode");
                CopyBatchEnvironment(batch,wrapper);
                return wrapper;
            }
            var command = "& " + QuotePs(path) + " " + string.Join(" ",args.Select(QuotePs)) +
                "; if (-not $? -and -not $LASTEXITCODE) { exit 1 }; exit $LASTEXITCODE";
            return StartInfo(engine, "-NoLogo", "-NoProfile", "-Command", command);
        }
        if (ext is ".cmd" or ".bat" || host == HostMode.CommandPrompt) return Batch(path,args);
        return StartInfo(path, [..args]);
    }
    private static void CopyBatchEnvironment(ProcessStartInfo source, ProcessStartInfo dest)
    {
        foreach (var item in source.Environment.Where(e => e.Key.StartsWith("COG_ARG_", StringComparison.Ordinal) || e.Key == "NoDefaultCurrentDirectoryInExePath"))
            dest.Environment[item.Key] = item.Value;
    }
    // Only generated placeholder names are interpolated into cmd syntax. Expand
    // values once, in quotes, without delayed expansion or a second CALL pass.
    private static ProcessStartInfo Batch(string path, IReadOnlyList<string> args)
    {
        var info = StartInfo(CommandPrompt);
        info.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";
        var slots = new List<string>();
        foreach (string value in new[] {path}.Concat(args))
        {
            if (value.IndexOfAny(['"', '\r', '\n','\0']) >= 0)
                throw new InvalidOperationException("This command needs a PowerShell or native launcher.");
            string key = "COG_ARG_" + slots.Count;
            info.Environment[key] = value;
            slots.Add("\"%" + key + "%\"");
        }
        info.Arguments = "/d /v:off /s /c \"" + string.Join(' ',slots) + "\"";
        return info;
    }
    public static ProcessStartInfo Codex(Settings settings, bool terminal, params string[] arguments) =>
        Invocation(settings, terminal, HostMode.Automatic, arguments);
    public static ProcessStartInfo Invocation(Settings settings, bool terminal, HostMode host, params string[] arguments)
        =>Invocation(settings,terminal,host,out _,arguments);
    internal static void PinNode(ProcessStartInfo info,string directory)
    {
        if(directory.Contains(';') || !Path.IsPathFullyQualified(directory))
            throw new InvalidOperationException("Choose a Node.js folder that can be represented in Windows PATH.");
        string inherited=info.Environment.TryGetValue("PATH",out string? value)?value??"":"";
        if(inherited.Length+directory.Length+1>32760)throw new InvalidOperationException("The selected process PATH is too long.");
        info.Environment["PATH"]=directory+";"+inherited;
        info.Environment["NoDefaultCurrentDirectoryInExePath"]="1";
        foreach(var key in ExcludedKeys)info.Environment.Remove(key);
    }
    internal static ProcessStartInfo Invocation(Settings settings,bool terminal,HostMode host,out string? nodeBin,params string[] arguments)
    {
        nodeBin=null;
        var info = Tool(settings.CodexPath,arguments,settings.PowerShellPath,host,settings.LauncherNode);
        if (host == HostMode.CommandPrompt && settings.CodexPath.EndsWith(".ps1",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("For Command Prompt, select the npm command launcher or a native executable.");
        if (host == HostMode.WindowsTerminal)
        {
            var wt = Discovery.TerminalPath() ?? throw new InvalidOperationException("Windows Terminal is unavailable.");
            // wt uses semicolons to separate tabs, even inside some quoted arguments.
            if (new[] { settings.WorkingDirectory, info.FileName }.Concat(info.ArgumentList).Any(a => a.Contains(';')))
                throw new InvalidOperationException("Use Automatic for a PowerShell script or a path containing a semicolon.");
            var window = StartInfo(wt,"-w","new","new-tab","--inheritEnvironment","-d",settings.WorkingDirectory);
            if (info.Arguments.Length == 0)
            {
                window.ArgumentList.Add(info.FileName);
                foreach(var a in info.ArgumentList) window.ArgumentList.Add(a);
            }
            else
            {
                // Terminal tokenizes arguments before launching the command. Keep
                // cmd's nested quotes out of that parser and restore them once.
                window.Environment["COG_BATCH_SYNTAX"]=info.Arguments;
                window.ArgumentList.Add(Discovery.ValidFile(settings.PowerShellPath)?settings.PowerShellPath:WindowsPowerShell);
                window.ArgumentList.Add("-NoLogo");
                window.ArgumentList.Add("-NoProfile");
                window.ArgumentList.Add("-Command");
                window.ArgumentList.Add("exit (Start-Process -FilePath ([Environment]::SystemDirectory+'\\cmd.exe') -ArgumentList $env:COG_BATCH_SYNTAX -Wait -NoNewWindow -PassThru).ExitCode");
            }
            CopyBatchEnvironment(info,window); info = window;
        }
        info.CreateNoWindow = !terminal;
        if(terminal)PrepareConsole(info);
        info.WorkingDirectory = settings.WorkingDirectory;
        info.Environment["CODEX_HOME"] = settings.CodexHome;
        foreach (var key in ExcludedKeys) info.Environment.Remove(key);
        if(Path.GetExtension(settings.CodexPath).ToLowerInvariant() is ".cmd" or ".ps1" or ".bat" &&
            Discovery.Classify(settings.CodexPath,"")?.Channel==Distribution.Npm)
        {
            string node=LauncherIdentity.WrapperNode(settings.CodexPath,settings.LauncherNode);
            nodeBin=Path.GetDirectoryName(node)!;
            PinNode(info,nodeBin);
        }
        return info;
    }
    public static void PrepareConsole(ProcessStartInfo info)
    {
        // A GUI started by a noninteractive runner can inherit TERM=dumb.
        // This is a new Windows console. Let Codex detect its actual host.
        if(info.Environment.TryGetValue("TERM",out string? term) && term?.Equals("dumb",StringComparison.OrdinalIgnoreCase)==true)
            info.Environment.Remove("TERM");
    }
    public static string Preview(ProcessStartInfo info,ScopedEnvironment? scope=null,string? nodeBin=null)
    {
        // Paste in PowerShell 7. Only child environment differences are included.
        var text = new StringBuilder("$p = [Diagnostics.ProcessStartInfo]::new(" + QuotePs(info.FileName) + ")\n");
        text.AppendLine("$p.UseShellExecute = $false");
        text.AppendLine("$p.WorkingDirectory = " + QuotePs(info.WorkingDirectory));
        if(!info.CreateNoWindow && !info.Environment.ContainsKey("TERM"))
            text.AppendLine("if ($p.Environment['TERM'] -eq 'dumb') { [void]$p.Environment.Remove('TERM') }");
        foreach (string key in ExcludedKeys) if (!info.Environment.ContainsKey(key))
            text.AppendLine("[void]$p.Environment.Remove(" + QuotePs(key) + ")");
        bool wtBatch=info.ArgumentList.Any(a=>a.Contains("$env:COG_BATCH_SYNTAX"));
        foreach (var pair in info.Environment.Where(e => e.Key is "CODEX_HOME" or "NoDefaultCurrentDirectoryInExePath" ||
                 (wtBatch && e.Key=="COG_BATCH_SYNTAX") ||
                 (e.Key.StartsWith("COG_ARG_",StringComparison.Ordinal) && int.TryParse(e.Key[8..],out _) &&
                  (info.Arguments.Contains("%"+e.Key+"%") || info.ArgumentList.Any(a=>a.Contains("%"+e.Key+"%")) ||
                   wtBatch && info.Environment["COG_BATCH_SYNTAX"]?.Contains("%"+e.Key+"%")==true))))
            text.AppendLine("$p.Environment[" + QuotePs(pair.Key) + "] = " + QuotePs(pair.Value ?? ""));
        if(scope!=null)text.Append(scope.Preview());
        if(nodeBin!=null)text.AppendLine("$p.Environment['PATH'] = "+QuotePs(nodeBin+";")+" + $p.Environment['PATH']");
        foreach (var arg in info.ArgumentList) text.AppendLine("$p.ArgumentList.Add(" + QuotePs(arg) + ")");
        if (info.Arguments.Length > 0) text.AppendLine("$p.Arguments = " + QuotePs(info.Arguments));
        return text.Append("[void][Diagnostics.Process]::Start($p)").ToString();
    }
}
public enum HostMode { Automatic, PowerShell, CommandPrompt, WindowsTerminal }
