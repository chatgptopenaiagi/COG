using Cog;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal static partial class GuardianUiTests
{
    // A real WPF window and planner. Substitute only the HTTP responses, using
    // a new process and empty profile. No listener or machine proxy changes.
    sealed class UnavailablePublisher : HttpMessageHandler
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Disconnected = new();
        public int Mode;
        public readonly TaskCompletionSource Connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            switch (Volatile.Read(ref Mode))
            {
                case 0:
                    Connected.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                    throw new InvalidOperationException();
                case 1:
                    return new HttpResponseMessage(HttpStatusCode.ProxyAuthenticationRequired)
                        {Content=new StringContent("Fixture proxy details must stay private")};
                default:
                    Disconnected.Enqueue(request.RequestUri!.Host);
                    throw new HttpRequestException("Fixture private connection information");
            }
        }
    }

    public static async Task OfflineSetup(Action<string,bool> check)
    {
        LocalData.SelectPrivateTools();
        LocalData.SecureDirectory(LocalData.Root);
        Environment.SetEnvironmentVariable("PATH",Environment.SystemDirectory);
        foreach (var key in new[]{"NODE_PATH","CODEX_PATH","NPM_CONFIG_PREFIX","OPENAI_API_KEY","CODEX_API_KEY","CODEX_ACCESS_TOKEN"})
            Environment.SetEnvironmentVariable(key,null);
        var window=new MainWindow {Title="COG test • disposable setup profile",ShowActivated=false,IsHitTestVisible=false};
        T Find<T>(string id) where T:class => (T)window.FindName(id);
        var nav=Find<ListBox>("Navigation");
        var setup=Find<InstallationCenter>("SetupPane");
        T Control<T>(string id) where T:class => (T)setup.FindName(id);
        void Click(string name)=>Control<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        string Message()=>Control<TextBlock>("Operation").Text;
        bool CanRetry()=>!setup.Busy && Control<Button>("CompleteSetup").IsEnabled && !Control<Button>("ApproveSetup").IsEnabled;
        var unavailable=new UnavailablePublisher();
        using var client=new HttpClient(unavailable);
        var transport=new PackageTransport(client);
        var slot=typeof(InstallationCenter).GetField("transport",BindingFlags.Instance|BindingFlags.NonPublic)!;
        slot.SetValue(setup,transport);
        if (!ReferenceEquals(slot.GetValue(setup),transport)) throw new InvalidOperationException("HTTP fixture unavailable.");
        var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(40)};
        int beats=0;
        timer.Tick+=(_,_)=>beats++;
        try
        {
            timer.Start();
            window.Show();
            await Until(()=>nav.SelectedIndex==14 && !setup.Busy && Message().Contains("Local checks complete"),75);
            check("Fresh private profile can plan setup without any selected development tools",CanRetry() && setup.IsVisible);
            Click("CompleteSetup");
            await unavailable.Connected.Task.WaitAsync(TimeSpan.FromSeconds(45));
            int first=beats;
            await Until(()=>beats>=first+4,5);
            check("Stalled metadata request leaves WPF responsive with Cancel available",
                setup.Busy && Control<Button>("StopButton").IsVisible && !Control<Button>("CompleteSetup").IsEnabled);
            Click("StopButton");
            await Until(()=>!setup.Busy,8);
            check("Cancel releases the installer and leaves no approval pending",CanRetry() && Message().Contains("Cancelled"));
            Volatile.Write(ref unavailable.Mode,1);
            Click("CompleteSetup");
            await Until(()=>!setup.Busy,55);
            check("Proxy authorization error offers a retry without exposing the response body",CanRetry() &&
                Message().Contains("proxy requires authorization") && !Message().Contains("Fixture"));
            Volatile.Write(ref unavailable.Mode,2);
            Click("CompleteSetup");
            await Until(()=>!setup.Busy,55);
            check("Offline retries are bounded and the error explains how to recover",CanRetry() &&
                unavailable.Disconnected.Count==3 && unavailable.Disconnected.All(h=>h=="registry.npmjs.org") && Message().Contains("Check connectivity") && !Message().Contains("Fixture"));
            unavailable.Disconnected.Clear();
            await setup.Prepare(new([ToolId.Codex])).WaitAsync(TimeSpan.FromSeconds(55));
            check("Standalone CLI tries each supported metadata source independently of ACP",CanRetry() &&
                unavailable.Disconnected.SequenceEqual(Enumerable.Repeat("releases.openai.com",3).Concat(Enumerable.Repeat("api.github.com",3))));
            var store=new InstallStore();
            check("Failed planning leaves no managed runtime or interrupted operation",
                store.Load().Versions.Count==0 && store.Pending()==null &&
                (!Directory.Exists(store.Cache) || !Directory.EnumerateFiles(store.Cache,"*",SearchOption.AllDirectories).Any()));
            nav.SelectedIndex=0;
            check("A project can be selected while the publisher is unavailable",Find<TextBox>("WorkingPath").IsEnabled);
            nav.SelectedIndex=12;
            check("Settings remain accessible offline",Find<CheckBox>("ThemeChoice").IsVisible);
            Find<RadioButton>("Expert").IsChecked=true;
            nav.SelectedIndex=9;
            check("Recovery choices remain accessible offline",Find<ComboBox>("RecipeChoice").IsVisible);
            nav.SelectedIndex=13;
            check("Diagnostics remain accessible offline",Find<TextBox>("LogText").IsVisible);
            nav.SelectedIndex=14;
            await Until(()=>!setup.Busy,65);
            check("Installation Center reopens for another attempt",setup.IsVisible && CanRetry());
        }
        finally { timer.Stop();setup.Stop();window.Close(); }
    }
}
