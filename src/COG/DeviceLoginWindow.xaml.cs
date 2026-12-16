using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace Cog;

public partial class DeviceLoginWindow : Window
{
    private readonly LoginCoordinator coordinator;
    private readonly Settings settings;
    private readonly bool fileCredentials;
    private readonly bool replaceExisting;
    private readonly CancellationTokenSource closed = new();
    private readonly DispatcherTimer countdown = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer clipboardTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly TemporaryCodeClipboard clipboard;
    private readonly string? viewerExecutable;
    private DeviceCodeTerminal? terminal;
    private DeviceLoginUpdate current = new(DeviceLoginState.Checking);
    private bool finished;
    private bool isClosed;
    private readonly TaskCompletionSource<DeviceLoginResult?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<DeviceLoginResult?> Completion => completion.Task;
    public DeviceLoginResult? Result { get; private set; }
    public int? BrowserProcessId { get; private set; }
    public DeviceLoginWindow(Settings settings, LoginCoordinator coordinator, bool fileCredentials = false,
        TemporaryCodeClipboard? codeClipboard = null, string? viewerExecutable = null, bool replaceExisting = false)
    {
        InitializeComponent(); this.settings = settings; this.coordinator = coordinator; this.fileCredentials = fileCredentials;
        this.replaceExisting=replaceExisting;
        var sensitive=new PrivateClipboard();
        clipboard=codeClipboard ?? new(sensitive.ReadOwned,sensitive.Write,sensitive.Clear);
        // A self-contained EXE can be renamed. Never pick up an unrelated sibling COG.exe.
        this.viewerExecutable=viewerExecutable??Environment.ProcessPath;
        TerminalButton.IsEnabled=System.IO.File.Exists(settings.PowerShellPath);
        HomeText.Text = settings.CodexHome;
        Loaded += async (_, _) =>
        {
            if(!SensitiveWindow.Protect(this,true))
            {
                Apply(new(DeviceLoginState.Failed));
                StateText.Text="Windows could not exclude this dialog from capture. No device code was requested. Use the Windows default browser method.";
                completion.TrySetResult(null);
                return;
            }
            await Run();
        };
        countdown.Tick += (_, _) => Tick();
        clipboardTimer.Tick += (_, _) => ClearClipboard();
        Closing += (_, _) => { isClosed = true; closed.Cancel(); coordinator.Cancel(); Cleanup(); };
    }
    private async Task Run()
    {
        countdown.Start();
        try
        {
            var progress=new Progress<DeviceLoginUpdate>(Apply); Result=await Task.Run(()=>coordinator.StartDevice(settings,progress,fileCredentials,closed.Token,replaceExisting:replaceExisting));
            if (!isClosed) Apply(new(Result.State));
        }
        catch { if (!isClosed) Apply(new(DeviceLoginState.Failed)); }
        finally { completion.TrySetResult(Result); }
    }
    private void Apply(DeviceLoginUpdate update)
    {
        if (isClosed || finished) return;
        current = update;
        bool hasCode = update.State is DeviceLoginState.AwaitingAuthorization or DeviceLoginState.CodeReady && DeviceOutputParser.IsCode(update.Code);
        CodeText.Text = hasCode ? update.Code : "—";
        CopyButton.IsEnabled = hasCode; BrowserButton.IsEnabled = hasCode && Browser.Supported(settings.BrowserPath);
        if (!hasCode) { ClearClipboard(); ExpiryText.Text = ""; }
        StateText.Text = update.State switch
        {
            DeviceLoginState.Checking => "Checking this Codex home…",
            DeviceLoginState.NotLoggedIn => "NOT LOGGED IN · Official login is required.",
            DeviceLoginState.WaitingForCode => "WAITING FOR CODE · Requesting a readable authorization code…",
            DeviceLoginState.CodeReady => "CODE READY · Copy the code and open the authorization page.",
            DeviceLoginState.Starting => "Requesting a new code from the official Codex CLI…",
            DeviceLoginState.AwaitingAuthorization => "Waiting for authorization in your browser.",
            DeviceLoginState.Verifying => "Verifying login in this same Codex home…",
            DeviceLoginState.Succeeded => replaceExisting?"The CLI confirmed ChatGPT sign-in. Check the selected account in Codex.":
                "Signed in with ChatGPT. Verified by the official Codex CLI.",
            DeviceLoginState.AlreadyAuthenticated => "This Codex home is already signed in with ChatGPT. No new login was started.",
            DeviceLoginState.Cancelled => "Login cancelled. Start a new attempt when you are ready.",
            DeviceLoginState.Expired => "This code expired. Close this dialog and start a new login.",
            _ => "Login could not be verified. Check connectivity and device-login permission, then start a new attempt."
        };
        terminal?.Update(update);
        finished = update.State is DeviceLoginState.Succeeded or DeviceLoginState.AlreadyAuthenticated or DeviceLoginState.Cancelled or DeviceLoginState.Expired or DeviceLoginState.Failed;
        if (finished)
        {
            countdown.Stop(); CancelButton.IsEnabled = false; TerminalButton.IsEnabled = false; CloseButton.Visibility = Visibility.Visible;
            terminal?.Dispose(); terminal = null;
        }
        else Tick();
    }
    private void Tick()
    {
        if (current.ExpiresAt is not { } until || current.Code is null) return;
        var left = until - DateTimeOffset.UtcNow;
        ExpiryText.Text = left > TimeSpan.Zero ? $"Expires in {Math.Ceiling(left.TotalSeconds / 60):0} minute(s)" : "Code expired";
        if (left <= TimeSpan.Zero) { CodeText.Text = "—"; CopyButton.IsEnabled = BrowserButton.IsEnabled = false; ClearClipboard(); }
    }
    private void CopyCode(object sender, RoutedEventArgs e)
    {
        if (current.Code is not { } code || current.ExpiresAt <= DateTimeOffset.UtcNow || finished) return;
        try { clipboard.Copy(code); clipboardTimer.Start(); ClipboardText.Text = "Code copied. Paste it into the authorization page. Clipboard clears after 30 seconds if unchanged."; }
        catch { ClipboardText.Text = "Clipboard is busy. Try Copy Code again."; }
    }
    private void ClearClipboard() { try { clipboard.Clear(); } catch { } clipboardTimer.Stop(); ClipboardText.Text = ""; }
    private void OpenBrowser(object sender, RoutedEventArgs e)
    {
        if (finished || current.Code is null || current.ExpiresAt <= DateTimeOffset.UtcNow) return;
        try { using var browser = Process.Start(Browser.DeviceBrowser(settings, fileCredentials ? System.IO.Path.Combine(settings.CodexHome, "cog-browser") : LocalData.Root)); BrowserProcessId = browser?.Id; }
        catch { ClipboardText.Text = "Choose a supported browser or complete authorization on another device."; }
    }
    private async void ShowTerminal(object sender, RoutedEventArgs e)
    {
        try
        {
            if(!System.IO.File.Exists(viewerExecutable) ||
                !await Task.Run(()=>LauncherIdentity.CanProbe(ToolId.PowerShell,settings.PowerShellPath)))throw new InvalidOperationException();
            if(isClosed || finished || terminal!=null)return;
            terminal ??= new(settings.PowerShellPath, viewerExecutable);
            terminal.Update(current);
            TerminalButton.IsEnabled = false;
        }
        catch { ClipboardText.Text = "The terminal could not open. You can continue with the code shown here."; }
    }
    private void CancelLogin(object sender, RoutedEventArgs e) { coordinator.Cancel(); ClearClipboard(); CodeText.Text = "—"; CopyButton.IsEnabled = BrowserButton.IsEnabled = false; }
    private void CloseDialog(object sender, RoutedEventArgs e) => Close();
    private void Cleanup() { countdown.Stop(); ClearClipboard(); CodeText.Text = "—"; current = new(DeviceLoginState.Cancelled); terminal?.Dispose(); terminal = null; }
}
