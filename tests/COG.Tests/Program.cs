using Cog;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
using Activity = Cog.Activity;

if (args.FirstOrDefault() == "--probe-github")
{
    var ghPath = Discovery.OnPath("gh.exe").First();
    var result = await Processes.Run(Processes.StartInfo(ghPath, "auth", "status", "--hostname", "github.com", "--json", "hosts", "--jq", "[.hosts[\"github.com\"][] | {active, login, state}]"), 15);
    var parsed = Github.ParseAuth(result);
    Console.WriteLine(JsonSerializer.Serialize(new { result.ExitCode, result.TimedOut, parsed.Authenticated, containsActive = result.Output.Contains("active"), networkError = result.Output.Contains("connect", StringComparison.OrdinalIgnoreCase), outputLength = result.Output.Length }));
    return parsed.Authenticated ? 0 : 1;
}
if (args.FirstOrDefault() == "--cross-user-seed")
{
    var synthetic = new Vault(Path.Combine(args[1], "private"));
    synthetic.Save(new(Guid.NewGuid(), "Synthetic cross-account fixture", "fixture", CredentialKind.ServiceConfiguration, "COG_SYNTHETIC_CROSS_USER"));
    File.WriteAllBytes(Path.Combine(args[1], "shared.dpapi"), Dpapi.Protect("COG_SYNTHETIC_CROSS_USER"u8.ToArray()));
    File.WriteAllText(Path.Combine(args[1], "owner.sid"), System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value);
    return 0;
}
if (args.FirstOrDefault() == "--cross-user-probe")
{
    bool aclDenied = false, decryptDenied = false;
    try { _ = File.ReadAllBytes(Path.Combine(args[1], "private", "vault.dpapi")); } catch (UnauthorizedAccessException) { aclDenied = true; }
    byte[] encrypted = File.ReadAllBytes(Path.Combine(args[1], "shared.dpapi"));
    try { Dpapi.Unprotect(encrypted); } catch (CryptographicException) { decryptDenied = true; }
    bool differentAccount = File.ReadAllText(Path.Combine(args[1], "owner.sid")) != System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
    var identity = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent());
    bool ordinaryAccount = !identity.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    File.WriteAllText(args[2], JsonSerializer.Serialize(new { aclDenied, decryptDenied, differentAccount, ordinaryAccount }));
    return aclDenied && decryptDenied && differentAccount && ordinaryAccount ? 0 : 1;
}
if (args.FirstOrDefault() == "--hold-pipe") { await Task.Delay(10000); return 0; }
if (args.FirstOrDefault() == "--spawn-pipe-holder")
{
    var childInfo = Processes.StartInfo(Environment.ProcessPath!, "--hold-pipe");
    // Redirecting stderr makes Windows explicitly inherit the parent's stdout handle.
    childInfo.RedirectStandardError = true;
    using var child = Process.Start(childInfo)!;
    File.WriteAllText(args[1], child.Id.ToString());
    Console.WriteLine("Fixture parent exiting while child owns stdout.");
    return 0;
}

var results = new List<object>(); int failures = 0;
void Check(string name, bool passed) { results.Add(new { name, passed }); Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}"); if (!passed) failures++; }
var root = Path.Combine(Path.GetTempPath(), "COG-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
LocalData.SelectProfile(Path.Combine(root,"synthetic-profile"));
try
{
    var vault = new Vault(root); var id = Guid.NewGuid(); var sentinel = "COG_TEST_" + Guid.NewGuid().ToString("N");
    vault.Save(new(id, "Synthetic credential", "test-user", CredentialKind.OpenAiApiKey, sentinel));
    var bytes = File.ReadAllBytes(vault.FilePath);
    Check("Vault excludes UTF-8 secret", !Encoding.UTF8.GetString(bytes).Contains(sentinel));
    Check("Vault excludes UTF-16 secret", !Encoding.Unicode.GetString(bytes).Contains(sentinel));
    Check("Metadata is also encrypted", !Encoding.UTF8.GetString(bytes).Contains("Synthetic credential"));
    Check("Current Windows user decrypts", vault.Reveal(id) == sentinel);
    Check("List does not expose secret", !JsonSerializer.Serialize(vault.List()).Contains(sentinel));
    vault.Save(new(id, "Synthetic credential", "", CredentialKind.OpenAiApiKey, "replacement"));
    Check("Explicit replacement", vault.List().Count == 1 && vault.Reveal(id) == "replacement");
    vault.Delete(id); Check("Deletion persists", new Vault(root).List().Count == 0);
    bool refused = false; try { vault.Save(new(Guid.NewGuid(), "ChatGPT", "", CredentialKind.ServicePassword, "synthetic")); } catch (InvalidOperationException) { refused = true; }
    Check("ChatGPT passwords rejected", refused);
    bytes[bytes.Length / 2] ^= 0x7f; File.WriteAllBytes(vault.FilePath, bytes);
    refused = false; try { vault.List(); } catch (CryptographicException) { refused = true; }
    Check("Tampered vault fails closed", refused);
    Check("Decryption error preserves vault", File.ReadAllBytes(vault.FilePath).SequenceEqual(bytes));
    var logger = new ActivityLog(root); logger.Write(Activity.VaultSaved);
    Check("Log excludes secret and label", File.ReadAllText(logger.FilePath).Contains("VaultSaved") && !File.ReadAllText(logger.FilePath).Contains(sentinel) && !File.ReadAllText(logger.FilePath).Contains("Synthetic credential"));
    Check("ChatGPT success parsing", AuthStatus.Parse(new(0, "Logged in using ChatGPT")).State == AuthState.ChatGpt);
    Check("API auth distinct from ChatGPT", AuthStatus.Parse(new(0, "Logged in using an API key - masked")).State == AuthState.ApiKey);
    Check("Unauthenticated parsing", AuthStatus.Parse(new(1, "Not logged in\n")).State == AuthState.Unauthenticated);
    Check("Bad config is an error", AuthStatus.Parse(new(1, "bad config")).State == AuthState.Error);
    Check("Unknown response fails closed", AuthStatus.Parse(new(0, "unknown")).State == AuthState.Error);
    Check("Timeout remains error", AuthStatus.Parse(new(-1, "", true)).State == AuthState.Error);
    Check("Nonzero exit cannot claim success", AuthStatus.Parse(new(1, "Logged in using ChatGPT")).State == AuthState.Error);
    Check("PowerShell quoting", Processes.QuotePs("C:\\O'Brien\\$(bad);x") == "'C:\\O''Brien\\$(bad);x'");
    Check("Numeric version ordering", Discovery.ParseVersion("codex-cli 0.169.0") > Discovery.ParseVersion("0.99.0"));
    var shells = await Discovery.PowerShell(); var shell = shells.FirstOrDefault(x => x.Eligible);
    Check("PowerShell 7 or later executes", shell is not null);
    var settings = new Settings { PowerShellPath = shell!.Path, WorkingDirectory = root };
    var codexes = await Discovery.Codex(settings); var codex = codexes.FirstOrDefault(x => x.Eligible);
    Check("Codex version verified", codex is not null); settings.CodexPath = codex!.Path;
    var liveAuth = AuthStatus.Parse(await Processes.Run(Processes.Codex(settings, false, "login", "status")));
    Check("Live auth status recognized", liveAuth.State != AuthState.Error); Console.WriteLine("INFO Existing authentication: " + liveAuth.State);
    var isolated = Path.Combine(root, "codex-empty"); Directory.CreateDirectory(isolated); settings.CodexHome = isolated;
    Check("Empty home is unauthenticated", AuthStatus.Parse(await Processes.Run(Processes.Codex(settings, false, "login", "status"))).State == AuthState.Unauthenticated);
    await HostTests.Run(root,settings,Check);
    if(args.Contains("--hosts-only"))return failures==0?0:1;
    await AdaptiveTests.Run(root,settings.Snapshot(),codex,shell,codexes,Check);
    var normal = AdaptiveTests.Terminal(settings, false); var full = AdaptiveTests.Terminal(settings,true);
    Check("Visible terminal preserves I/O", !normal.CreateNoWindow && !normal.RedirectStandardInput && !normal.RedirectStandardOutput);
    Check("Normal sandbox explicit", Processes.Preview(normal).Contains("'workspace-write'"));
    Check("Full access preserves approvals", Processes.Preview(full).Contains("'danger-full-access'") && Processes.Preview(full).Contains("'on-request'") && !Processes.Preview(full).Contains("bypass"));
    Check("No silent elevation", !normal.UseShellExecute && normal.Verb != "runas");
    Check("Ambient API credentials excluded", !normal.Environment.ContainsKey("OPENAI_API_KEY") && !normal.Environment.ContainsKey("CODEX_ACCESS_TOKEN"));
    var timeoutResult = await Processes.Run(Processes.StartInfo(shell.Path, "-NoProfile", "-Command", "Start-Sleep 20"), 1);
    Check("Hung process bounded", timeoutResult.TimedOut);
    var holderFile = Path.Combine(root, "holder.pid"); var watch = Stopwatch.StartNew();
    var inheritedPipe = await Processes.Run(Processes.StartInfo(Environment.ProcessPath!, "--spawn-pipe-holder", holderFile), 1);
    Check("Inherited pipe cannot outlive command deadline", inheritedPipe.TimedOut && watch.Elapsed < TimeSpan.FromSeconds(5));
    // The test job bounds its own descendants. Do not act on a PID from a file.
    watch.Restart();
    var probeInfo = Processes.StartInfo(Environment.ProcessPath!, "--spawn-pipe-holder", holderFile);
    using (var probe = new StdioProbe(probeInfo, discardOutput: true))
        Check("A protocol parent exits successfully with its stdout still inherited",
            await probe.CloseInputAsync(TimeSpan.FromSeconds(5), CancellationToken.None) == 0);
    Check("Disposing the protocol job does not wait on a descendant's stdout", watch.Elapsed < TimeSpan.FromSeconds(6));
    var visible = Processes.StartInfo(Environment.ProcessPath!, "--hold-pipe");
    visible.CreateNoWindow = false;
    bool visibleRefused = false;
    try { using var invalid = new StdioProbe(visible); } catch (ArgumentException) { visibleRefused = true; }
    Check("Visible terminals cannot be enrolled in a protocol job", visibleRefused);
    var browsers = Discovery.Browsers(); Check("Supported browser discovered", browsers.Count > 0);
    if (browsers.Count > 0)
    {
        settings.BrowserPath = browsers[0]; settings.UngoogledConfirmed = true;
        var browser = Browser.DeviceBrowser(settings, root);
        Check("Selected browser executable", browser.FileName == browsers[0]);
        Check("Isolated browser profile", browser.ArgumentList.Any(a=>a.StartsWith("--user-data-dir=" + Path.Combine(root, "browser-profile"))));
        Check("Official device URL", browser.ArgumentList.Last() == "https://auth.openai.com/codex/device");
        settings.UngoogledConfirmed = false; refused = false;
        Check("No forced Chromium confirmation",Browser.DeviceBrowser(settings,root).FileName==settings.BrowserPath);
    }
    Check("Wrong executable rejected", !Browser.IsChromium(shell.Path));
    Check("Missing browser rejected", !Browser.IsChromium(Path.Combine(root, "chrome.exe")));
    Check("Standard login follows Windows default", Browser.CanStandardLogin(settings)==File.Exists(Browser.DefaultHttps()));
    var github = await Github.Check(); Check("Git and gh execute", github.GitVersion != "Missing" && github.GhVersion != "Missing");
    Check("GitHub existing session recognized", github.Authenticated && github.Account.Length > 0);
    Check("GitHub selects the active account", Github.ParseAuth(new(0, "[{\"active\":false,\"login\":\"old-account\",\"state\":\"success\"},{\"active\":true,\"login\":\"current-account\",\"state\":\"success\"}]")).Account == "current-account");
    Check("GitHub JSON exit zero is not authentication", !Github.ParseAuth(new(0, "[{\"active\":true,\"login\":\"expired-account\",\"state\":\"failed\"}]")).Authenticated);
    Check("GitHub rejects missing active account", !Github.ParseAuth(new(0, "[{\"active\":false,\"login\":\"inactive-account\",\"state\":\"success\"}]")).Authenticated);
    Check("GitHub rejects unknown status format", !Github.ParseAuth(new(0, "malformed")).Authenticated);
    // Synthetic pipe receiver: never submits a real credential or changes official authentication.
    var fixture = Path.Combine(root, "fixture.ps1");
    File.WriteAllText(fixture, "param([Parameter(ValueFromRemainingArguments=$true)][string[]]$Rest)\n$value=[Console]::In.ReadLine(); if($value -eq 'COG_SYNTHETIC_STDIN_TEST'){Start-Sleep -Milliseconds 500;exit 0};exit 1");
    settings.CodexPath = fixture;
    new InstallStore().Change(index=>LauncherIdentity.ReviewFile(index,ToolId.Codex,fixture,LauncherIdentity.Digest(fixture),false));
    using var coordinator = new LoginCoordinator();
    var first = coordinator.UseApiKey(settings, () => "COG_SYNTHETIC_STDIN_TEST");
    bool duplicateBlocked = false; try { await coordinator.UseApiKey(settings, () => "SHOULD_NOT_RUN"); } catch (InvalidOperationException) { duplicateBlocked = true; }
    Check("Only one login attempt", duplicateBlocked);
    Check("API key uses standard input", await first == 0);
    Check("Login gate released", !coordinator.IsActive);
    await DeviceLoginTests.Run(root, shell.Path, Check);
    await GuardianTests.Run(root, shell.Path, Check);
}
catch (Exception ex) { Console.WriteLine("Failure in " + ex.TargetSite?.Name + " near " + new StackTrace(ex,true).GetFrame(0)?.GetFileLineNumber()); Check("Unexpected " + ex.GetType().Name, false); }
var report = new { dateUtc = DateTimeOffset.UtcNow, failures, results };
var output = args.FirstOrDefault() ?? Path.Combine(root, "results.json"); Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"{results.Count} checks; {failures} failures.");
// The isolated temporary home belongs to the CLI. Never remove SQLite sidecars.
return failures == 0 ? 0 : 1;
