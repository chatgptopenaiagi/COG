using Cog;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

internal static class Program
{
    private const string FixtureCode = "AB12-CD345"; // Synthetic, never submitted to an authentication service.
    private static readonly List<object> Checks = [];
    private static int failures;
    private static string? installedRoot;
    private static void Check(string name, bool passed) { Checks.Add(new { name, passed }); if (!passed) failures++; Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}"); }
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--probe-terminal") return Probe(int.Parse(args[1]), args[2]);
        if (args.Length is 3 or 4 && args[0] == "--installed")
        {
            installedRoot = Path.GetFullPath(args[1]);
            AssemblyLoadContext.Default.Resolving += (_, name) =>
            {
                if(name.Name is not ("COG.Core" or "COG"))return null;
                string candidate = Path.Combine(installedRoot, name.Name + ".dll");
                return File.Exists(candidate) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate) : null;
            };
            args = args[2..];
        }
        return StartTests(args);
    }

    // Keep references to COG out of the entry point. The JIT resolves them
    // before executing Main, earlier than the installed-assembly handler.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int StartTests(string[] args)
    {
        bool mainOnly=args.Contains("--window-only");
        string report = Path.GetFullPath(args.FirstOrDefault() ?? "ui-tests.json");
        string root = Path.Combine(Path.GetTempPath(), "COG-ui-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        LocalData.SelectProfile(Path.Combine(root,"synthetic-profile"));
        Environment.SetEnvironmentVariable("CODEX_HOME",Directory.CreateDirectory(Path.Combine(root,"empty-home")).FullName);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/COG;component/Styles.xaml") });
        app.Startup += async (_, _) =>
        {
            try
            {
                if(args.Contains("--offline-setup"))
                {
                    if(installedRoot is not null)
                        Check("Network fixture uses the installed application and core",new[]{typeof(InstallationCenter),typeof(PackageTransport)}
                            .All(t=>StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(t.Assembly.Location),installedRoot)));
                    await GuardianUiTests.OfflineSetup(Check);
                }
                else
                {
                    if(!mainOnly)await Run(root);
                    await GuardianUiTests.Run(root, (await Discovery.PowerShell()).First(p => p.Eligible).Path, Check);
                }
            }
            catch (Exception ex) { Check("Unexpected UI fixture error: " + ex.GetType().Name, false); Console.Error.WriteLine(ex.StackTrace); }
            finally
            {
                Directory.CreateDirectory(Path.GetDirectoryName(report)!);
                File.WriteAllText(report, JsonSerializer.Serialize(new { dateUtc = DateTimeOffset.UtcNow, failures, checks = Checks }, new JsonSerializerOptions { WriteIndented = true }));
                // Retain the disposable test root for local review. Do not remove CLI-managed database files.
                app.Shutdown(failures == 0 ? 0 : 1);
            }
        };
        return app.Run();
    }
    private static async Task Until(Func<bool> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition()) { if (DateTime.UtcNow > deadline) throw new TimeoutException(); await Task.Delay(100); }
    }
    private static T Find<T>(DeviceLoginWindow window, string name) where T : class => (T)window.FindName(name);
    private static void Click(DeviceLoginWindow window, string name) => Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Run(string root)
    {
        if (installedRoot is not null) Check("GUI tests execute the installed COG assemblies", Path.GetDirectoryName(typeof(DeviceLoginWindow).Assembly.Location)!.Equals(installedRoot, StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(typeof(LoginCoordinator).Assembly.Location)!.Equals(installedRoot, StringComparison.OrdinalIgnoreCase));
        var shell = (await Discovery.PowerShell()).First(p => p.Eligible).Path;
        var payload=PrivateClipboard.Payload("synthetic");
        Check("Sensitive clipboard payload opts out of Windows history and cloud sync",
            payload.GetText()=="synthetic" && payload.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") &&
            payload.GetDataPresent("CanIncludeInClipboardHistory") && payload.GetDataPresent("CanUploadToCloudClipboard"));
        string fixture = Path.Combine(root, "cli-fixture.ps1");
        File.WriteAllText(fixture, """
            param([Parameter(ValueFromRemainingArguments=$true)][string[]]$Rest)
            $mode=Get-Content -LiteralPath (Join-Path $env:CODEX_HOME 'scenario.txt') -Raw
            $marker=Join-Path $env:CODEX_HOME 'signed-in.marker'
            if($Rest -contains 'status'){
                if($mode -in 'already','change' -or (Test-Path -LiteralPath $marker)){Write-Output 'Logged in using ChatGPT';exit 0}
                Write-Output 'Not logged in';exit 1
            }
            [Console]::Out.WriteLine(([char]27)+'[1;32m'+('AB12'+'-'+'CD345')+([char]27)+'[0m')
            if($mode -eq 'expire'){Write-Output 'This code expires in 2 seconds'}
            [Console]::Out.Flush()
            $deadline=[DateTime]::UtcNow.AddSeconds(90)
            while(!(Test-Path -LiteralPath (Join-Path $env:CODEX_HOME 'complete.signal')) -and [DateTime]::UtcNow -lt $deadline){Start-Sleep -Milliseconds 100}
            if($mode -eq 'fail'){exit 1}
            Set-Content -LiteralPath $marker -Value 'synthetic success'
            exit 0
            """);
        new InstallStore().Change(index=>LauncherIdentity.ReviewFile(index,ToolId.Codex,fixture,LauncherIdentity.Digest(fixture),false));
        foreach (string mode in new[] { "success", "cancel", "expire", "fail", "retry", "already", "change" })
        {
            string home = Path.Combine(root, mode); Directory.CreateDirectory(home); File.WriteAllText(Path.Combine(home, "scenario.txt"), mode);
            var settings = new Settings { CodexPath = fixture, PowerShellPath = shell, CodexHome = home, WorkingDirectory = root };
            if (mode == "success") settings.BrowserPath = Discovery.Browsers().First();
            using var login = new LoginCoordinator();
            string? localClipboard=null;
            var clipboard=new TemporaryCodeClipboard(()=>localClipboard,text=>localClipboard=text,()=>localClipboard=null);
            var window = new DeviceLoginWindow(settings, login, fileCredentials: true,codeClipboard:clipboard,
                viewerExecutable:Path.Combine(installedRoot??AppContext.BaseDirectory,"COG.exe"),replaceExisting:mode=="change");
            window.Title="COG test • synthetic device code • no sign-in";
            window.ShowActivated=false;
            window.ShowInTaskbar=false;
            window.WindowStartupLocation=WindowStartupLocation.Manual;
            window.Left=-20000;
            window.Top=-20000;
            window.IsHitTestVisible=false;
            // External navigation is never part of a synthetic authentication test.
            var handler=typeof(DeviceLoginWindow).GetMethod("OpenBrowser",BindingFlags.NonPublic|BindingFlags.Instance)!;
            Find<Button>(window,"BrowserButton").Click-=handler.CreateDelegate<RoutedEventHandler>(window);
            try
            {
                window.Show();
                var code = Find<TextBlock>(window, "CodeText");
                await Until(() => code.Text == FixtureCode || window.Completion.IsCompleted);
                if (mode == "success")
                {
                    var browser=Browser.DeviceBrowser(settings,Path.Combine(home,"cog-browser"));
                    Check("Browser launch plan targets only the official device page",browser.FileName==settings.BrowserPath &&
                        browser.ArgumentList.Last()==DeviceCodeTerminal.AuthorizationUrl && !browser.ArgumentList.Any(a=>a.Contains(FixtureCode)));
                }
                if (mode != "already")
                {
                    Check("Native dialog shows clean nine-character code: " + mode, code.Text == FixtureCode && !code.Text.Contains('\x1b') && code.Text.Replace("-", "").Length == 9 && code.FontSize >= 40);
                    Check("Only the chosen browser controls local navigation: " + mode, Find<Button>(window, "BrowserButton").IsEnabled==(mode=="success"));
                    Click(window, "CopyButton"); Check("Copy Code copies exact displayed value: " + mode, localClipboard == FixtureCode);
                    if (mode == "success")
                    {
                        Click(window, "TerminalButton");
                        var terminalField=typeof(DeviceLoginWindow).GetField("terminal",BindingFlags.NonPublic | BindingFlags.Instance)!;
                        await Until(()=>terminalField.GetValue(window)!=null);
                        var terminal=terminalField.GetValue(window)!;
                        var process = (Process)typeof(DeviceCodeTerminal).GetField("process", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(terminal)!;
                        bool visible = false;
                        for (int i = 0; i < 20 && !visible; i++)
                        {
                            string probeReport = Path.Combine(root, "console-probe.json");
                            var result = await Processes.Run(Processes.StartInfo(Environment.ProcessPath!, "--probe-terminal", process.Id.ToString(), probeReport), 5);
                            visible = result.ExitCode == 0;
                            if (!visible) await Task.Delay(300);
                        }
                        Check("PowerShell terminal shows sanitized code from native COG executable", visible);
                        if (!visible)
                        {
                            string probeReport = Path.Combine(root, "console-probe.json");
                            if (File.Exists(probeReport)) Console.WriteLine(File.ReadAllText(probeReport));
                            var writer = (Task)typeof(DeviceCodeTerminal).GetField("writer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(terminal)!;
                            Console.WriteLine(JsonSerializer.Serialize(new { viewerExited = process.HasExited, writerState = writer.Status.ToString(), writerError = writer.Exception?.InnerException?.GetType().Name }));
                        }
                    }
                    if (mode == "cancel") { localClipboard="newer content"; Click(window, "CancelButton"); }
                    else if (mode == "success")
                    {
                        await Task.Delay(TimeSpan.FromSeconds(31));
                        Check("Clipboard timer clears code while login remains pending", !window.Completion.IsCompleted && localClipboard==null);
                        File.WriteAllText(Path.Combine(home, "complete.signal"), "complete");
                    }
                    else if (mode != "expire") File.WriteAllText(Path.Combine(home, "complete.signal"), "complete");
                }
                var outcome = await window.Completion.WaitAsync(TimeSpan.FromSeconds(20));
                await Task.Delay(100);
                DeviceLoginState expected = mode switch { "cancel" => DeviceLoginState.Cancelled, "expire" => DeviceLoginState.Expired, "fail" => DeviceLoginState.Failed, "already" => DeviceLoginState.AlreadyAuthenticated, _ => DeviceLoginState.Succeeded };
                Check("Native dialog completion state: " + mode, outcome?.State == expected);
                Check("Completed dialog clears code and disables copying: " + mode, code.Text == "—" && !Find<Button>(window, "CopyButton").IsEnabled && !Find<Button>(window, "BrowserButton").IsEnabled);
                if (mode == "cancel") Check("Cancellation preserves newer clipboard contents", localClipboard=="newer content");
                else Check("Finished attempt clears owned clipboard: " + mode, localClipboard==null);
            }
            finally { window.Close(); await window.Completion.WaitAsync(TimeSpan.FromSeconds(10)); }
        }
        foreach (string file in new[] { "activity.log", "settings.json" })
        {
            string path = Path.Combine(LocalData.Root, file);
            Check("Temporary code absent from " + file, !File.Exists(path) || !File.ReadAllText(path).Contains(FixtureCode));
        }
    }
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AttachConsole(uint id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint sharing, IntPtr security, uint creation, uint flags, IntPtr template);
    [StructLayout(LayoutKind.Sequential)] private struct Coord { public short X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public short Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct ScreenInfo { public Coord Size, Cursor; public short Attributes; public Rect Window; public Coord Maximum; }
    [DllImport("kernel32.dll")] private static extern bool GetConsoleScreenBufferInfo(IntPtr handle, out ScreenInfo info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool ReadConsoleOutputCharacter(IntPtr handle, StringBuilder text, uint length, Coord start, out uint read);
    private static int Probe(int pid, string report)
    {
        FreeConsole(); bool attached = AttachConsole((uint)pid); int attachError = Marshal.GetLastWin32Error(); bool clean = false; bool opened = false; bool screen = false; uint readCount = 0;
        if (attached)
        {
            // This probe has redirected stdout. Open the attached console explicitly rather than reading that pipe.
            using var console = CreateFile("CONOUT$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            var handle = console.DangerousGetHandle();
            opened = !console.IsInvalid;
            screen = opened && GetConsoleScreenBufferInfo(handle, out _);
            if (opened && GetConsoleScreenBufferInfo(handle, out var info))
            {
                int length = Math.Min(131072, info.Size.X * info.Size.Y); var text = new StringBuilder(length);
                if (ReadConsoleOutputCharacter(handle, text, (uint)length, default, out readCount)) clean = text.ToString().Contains("DEVICE CODE: " + FixtureCode) && !text.ToString().Contains('\x1b');
            }
            FreeConsole();
        }
        File.WriteAllText(report, JsonSerializer.Serialize(new { attached, attachError, opened, screen, readCount, sanitizedCodeVisible = clean }));
        return clean ? 0 : 1;
    }
}
