using Cog;
using System.Diagnostics;

internal static class DeviceLoginTests
{
    private sealed class InlineProgress(Action<DeviceLoginUpdate> action) : IProgress<DeviceLoginUpdate> { public void Report(DeviceLoginUpdate value) => action(value); }
    public static async Task Run(string root, string shell, Action<string, bool> check)
    {
        var clean = new AnsiCleaner();
        check("ANSI CSI stripped across chunks", clean.Feed("\x1b[1;") + clean.Feed("32mAB12-CD345\x1b[0m") == "AB12-CD345");
        clean = new();
        check("ANSI OSC and DCS payloads discarded", clean.Feed("\x1b]0;hidden\ahello\x1bPsecret\x1b\\") == "hello");
        clean = new();
        check("ANSI C1 controls stripped", clean.Feed("\u009b31mtest\u009b0m") == "test");
        var parser = new DeviceOutputParser();
        parser.Feed("\x1b[1mAB12-"); parser.Feed("CD345\x1b[0m\r\n");
        check("Current nine-character formatted code detected", parser.Code == "AB12-CD345");
        parser.Feed("ZZ99-XX888\n");
        check("Second output value cannot replace attempt code", parser.Code == "AB12-CD345");
        parser.Clear(); check("Code cleared from parser", parser.Code is null);
        parser = new(); parser.Feed("https://example.invalid/AB12-CD345\nToken AB12-CD345 suffix\nAB12-CD3456\nnotacode1\n");
        check("URLs prose wrong-length and lowercase values rejected", parser.Code is null);
        parser.Feed("Authorization code: ABC123DEF\n");
        check("Unhyphenated nine-character code supported", parser.Code == "ABC123DEF");
        parser = new(); parser.Feed(new string('x', 5000) + "AB12-CD345\n"); parser.Feed("ZX98-YW765\n");
        check("Oversized output line bounded and next line recovered", parser.Code == "ZX98-YW765");
        parser.Feed("This code expires in 2 minutes\n"); check("Reported expiry parsed", parser.Lifetime == TimeSpan.FromMinutes(2));
        parser.Feed("authorization expired\n"); check("Expiry error recognized", parser.Expired);
        string? clipboard = "user content";
        var temporary = new TemporaryCodeClipboard(() => clipboard, text => clipboard = text, () => clipboard = null);
        temporary.Copy("AB12-CD345"); check("Clipboard contains exact cleaned code", clipboard == "AB12-CD345");
        temporary.Clear(); check("Owned temporary clipboard value cleared", clipboard is null);
        temporary.Copy("AB12-CD345"); clipboard = "new user content"; temporary.Clear();
        check("Unrelated newer clipboard content preserved", clipboard == "new user content");
        bool rejected = false; try { temporary.Copy("not a code"); } catch (ArgumentException) { rejected = true; }
        check("Clipboard refuses malformed code", rejected);
        check("Progress string does not expose code", !new DeviceLoginUpdate(DeviceLoginState.AwaitingAuthorization, "AB12-CD345").ToString()!.Contains("AB12-CD345"));

        string fixture = Path.Combine(root, "device-fixture.ps1");
        File.WriteAllText(fixture, """
            param([Parameter(ValueFromRemainingArguments=$true)][string[]]$Rest)
            $mode=Get-Content -LiteralPath (Join-Path $env:CODEX_HOME 'scenario.txt') -Raw
            $marker=Join-Path $env:CODEX_HOME 'signed-in.marker'
            Add-Content -LiteralPath (Join-Path $env:CODEX_HOME 'calls.txt') -Value ($Rest -join ' ')
            if($Rest -contains 'status'){
                if($mode -eq 'badstatus'){Write-Output 'configuration unavailable';exit 1}
                if($mode -eq 'already' -or (Test-Path -LiteralPath $marker)){Write-Output 'Logged in using ChatGPT';exit 0}
                Write-Output 'Not logged in';exit 1
            }
            if($mode -eq 'changed-format'){Write-Output 'Future authorization format not recognized';Start-Sleep -Seconds 60;exit 1}
            $code='AB12'+'-'+'CD345'
            $line=([char]27)+'[1;32m'+$code+([char]27)+'[0m'
            if($mode -eq 'stderr'){[Console]::Error.WriteLine($line)}else{[Console]::Out.WriteLine($line)}
            [Console]::Out.Flush();[Console]::Error.Flush()
            if($mode -eq 'hang'){Start-Sleep -Seconds 30;exit 1}
            if($mode -eq 'expire'){Write-Output 'Device code expired';exit 1}
            if($mode -eq 'fail'){exit 1}
            if($mode -eq 'false-success'){exit 0}
            Set-Content -LiteralPath $marker -Value 'synthetic fixture success'
            exit 0
            """);
        new InstallStore().Change(index=>LauncherIdentity.ReviewFile(index,ToolId.Codex,fixture,LauncherIdentity.Digest(fixture),false));
        Settings Configure(string mode)
        {
            string home = Path.Combine(root, "device-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(home);
            File.WriteAllText(Path.Combine(home, "scenario.txt"), mode);
            return new() { PowerShellPath = shell, CodexPath = fixture, CodexHome = home, WorkingDirectory = root };
        }
        using var coordinator = new LoginCoordinator();
        foreach (var pair in new[] { ("success", DeviceLoginState.Succeeded), ("stderr", DeviceLoginState.Succeeded), ("fail", DeviceLoginState.Failed), ("false-success", DeviceLoginState.Failed), ("expire", DeviceLoginState.Expired), ("already", DeviceLoginState.AlreadyAuthenticated), ("badstatus", DeviceLoginState.Failed) })
        {
            var settings = Configure(pair.Item1); string initialHome = settings.CodexHome;
            var updates = new List<DeviceLoginUpdate>();
            var progress = new InlineProgress(update => { lock (updates) updates.Add(update); if (update.Code is not null) settings.CodexHome = Path.Combine(root, "unrelated-home"); });
            var result = await coordinator.StartDevice(settings, progress, fileCredentials: true);
            check("Device login scenario: " + pair.Item1, result.State == pair.Item2 && !coordinator.IsActive);
            var calls = File.ReadAllLines(Path.Combine(initialHome, "calls.txt"));
            check("Same home and file storage retained: " + pair.Item1, calls.All(line => line.Contains("cli_auth_credentials_store")) && !Directory.Exists(Path.Combine(root, "unrelated-home")));
            check("Terminal state contains no code: " + pair.Item1, updates.Count > 0 && updates[^1].Code is null);
            if (pair.Item1 == "already") check("Authenticated home starts no new authorization", calls.Length == 1 && updates.All(update => update.Code is null));
            if (pair.Item1 is "success" or "stderr") check("ANSI-free code from " + pair.Item1, updates.Any(update => update.Code == "AB12-CD345") && result.StatusExitCode == 0);
            if (pair.Item1 == "success") check("Explicit device authentication state sequence", new[] { DeviceLoginState.NotLoggedIn, DeviceLoginState.StartingLogin, DeviceLoginState.WaitingForCode, DeviceLoginState.CodeReady, DeviceLoginState.WaitingForHumanAuthorization, DeviceLoginState.VerifyingLogin, DeviceLoginState.Authenticated }.All(state => updates.Any(update => update.State == state)));
        }
        var replacement=Configure("already");
        var changed=await coordinator.StartDevice(replacement,replaceExisting:true);
        var replacementCalls=File.ReadAllLines(Path.Combine(replacement.CodexHome,"calls.txt"));
        check("An explicit account change uses a fresh device authorization without logging out first",
            changed.State==DeviceLoginState.Succeeded && replacementCalls.SequenceEqual(["login status","login --device-auth","login status"]));
        var pending = Configure("hang"); var codeReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempt = coordinator.StartDevice(pending, new InlineProgress(update => { if (update.Code is not null) codeReady.TrySetResult(); }));
        await codeReady.Task.WaitAsync(TimeSpan.FromSeconds(20));
        bool overlap = false; try { await coordinator.StartDevice(Configure("success")); } catch (InvalidOperationException) { overlap = true; }
        check("Overlapping device attempt prevented", overlap);
        overlap = false; try { await coordinator.UseApiKey(pending, () => "synthetic"); } catch (InvalidOperationException) { overlap = true; }
        check("Device and API-key login share one gate", overlap);
        var watch = Stopwatch.StartNew(); coordinator.Cancel(); var cancelled = await attempt.WaitAsync(TimeSpan.FromSeconds(5));
        check("Cancellation terminates pending flow promptly", cancelled.State == DeviceLoginState.Cancelled && watch.Elapsed < TimeSpan.FromSeconds(5) && !coordinator.IsActive);
        var expired = await coordinator.StartDevice(Configure("hang"), maximumDuration: TimeSpan.FromSeconds(2));
        check("Deadline ends pending login without success", expired.State == DeviceLoginState.Expired && !coordinator.IsActive);
        var invalid = Configure("success"); invalid.CodexHome = "relative-home";
        check("Invalid home fails and releases gate", (await coordinator.StartDevice(invalid)).State == DeviceLoginState.Failed && !coordinator.IsActive);
        check("Fresh attempt works after cancellation and failure", (await coordinator.StartDevice(Configure("success"))).State == DeviceLoginState.Succeeded);
        watch.Restart();
        var changedFormat = await coordinator.StartDevice(Configure("changed-format"));
        check("Unexpected device format fails gracefully within code deadline", changedFormat.State == DeviceLoginState.Failed && watch.Elapsed < TimeSpan.FromSeconds(50) && !coordinator.IsActive);
    }
}
