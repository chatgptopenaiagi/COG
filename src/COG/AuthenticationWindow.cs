using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Activity=Cog.Activity;

namespace Cog;

internal static class SensitiveWindow
{
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
    internal static bool Protect(Window window,bool enabled)
    {
        var handle=new WindowInteropHelper(window).Handle;
        return handle!=IntPtr.Zero && SetWindowDisplayAffinity(handle,enabled?0x11u:0);
    }
}
public partial class MainWindow
{
    private readonly Vault vault=new(LocalData.Root);
    private readonly LoginCoordinator login=new();
    private readonly DispatcherTimer revealTimer=new(){Interval=TimeSpan.FromSeconds(15)};
    private readonly DispatcherTimer clipboardTimer=new(){Interval=TimeSpan.FromSeconds(30)};
    private Guid? editing;
    private readonly PrivateClipboard privateClipboard=new();
    private DeviceLoginWindow? deviceWindow;
    private bool hasDefaultBrowser;
    private const string DeviceMethod="Device code";
    private const string StandardMethod="Windows default browser";
    private void ConfigureAuth()
    {
        var selected=LoginMode.SelectedItem as string;
        var methods=new List<string>();
        if(caps?.Has("device login")==true && caps.Has("login status"))methods.Add(DeviceMethod);
        if(caps?.Has("login")==true && hasDefaultBrowser)methods.Add(StandardMethod);
        LoginMode.ItemsSource=methods;
        LoginMode.SelectedIndex=methods.Count==0?-1:Math.Max(0,methods.IndexOf(selected??""));
        LoginButton.IsEnabled=methods.Count>0 && !login.IsActive;
        ChangeUser.IsEnabled=LoginButton.IsEnabled;
        LogoutButton.IsEnabled=caps?.Has("logout")==true && !login.IsActive;
        UseKeyButton.IsEnabled=caps?.Has("key via stdin")==true && !login.IsActive;
    }
    private async void SignOutClick(object sender,RoutedEventArgs e)
    {
        if(login.IsActive || caps?.Has("logout")!=true || !await VerifyForAction() || caps?.Has("logout")!=true)return;
        var probe=Discovery.ProbeSettings(settings,settings.CodexPath);
        if(!Confirm("Sign out of Codex for this home?\n"+probe.CodexHome+
            "\n\nThe official CLI will remove its saved authentication. Other tools and active sessions using it may lose access."))return;
        LogoutButton.IsEnabled=false;
        try
        {
            var result=await Task.Run(()=>Processes.Run(Processes.Codex(LauncherIdentity.CheckedSelection(probe),false,"logout"),20,lifetime.Token,0,false));
            if(result.ExitCode!=0)Error("The CLI did not confirm sign-out. Verify authentication status.");
            await CheckAuth();
        }
        catch{if(!closing)Error("Sign-out failed. Check the selected CLI and retry.");}
        finally{if(!closing)ConfigureAuth();}
    }
    private async void LoginClick(object sender,RoutedEventArgs e)
    {
        if(login.IsActive){deviceWindow?.Activate();return;}
        string? selected=LoginMode.SelectedItem as string;
        try
        {
            if(selected==null || !await VerifyForAction() || !LoginMode.Items.Contains(selected))return;
            var copy=Discovery.ProbeSettings(settings,settings.CodexPath);
            bool device=selected==DeviceMethod;
            bool change=sender==ChangeUser;
            string action=change?"Start a fresh sign-in to change the account?":"Start official Codex sign-in?";
            if(!Confirm($"{action}\n\n{selected}\n{copy.CodexHome}\n\nChoose your account on OpenAI’s sign-in page. Completing authorization can replace saved credentials and affect other sessions using this home."))return;
            LoginButton.IsEnabled=false;UseKeyButton.IsEnabled=false;
            readiness.Cancel(Instrument.Authentication);
            Event(Activity.LoginStarted,"Complete the official Codex authorization.");
            if(device)
            {
                deviceWindow=new DeviceLoginWindow(copy,login,replaceExisting:change){Owner=this};
                var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                deviceWindow.Closed+=(_,_)=>closed.TrySetResult();
                deviceWindow.Show();
                await deviceWindow.Completion;
                if(!closing)await CheckAuth();
                await closed.Task;deviceWindow=null;
            }
            else
            {
                CancelSignIn.Content="Stop waiting";
                if(await Task.Run(()=>login.StartBrowser(copy,lifetime.Token))==-1)
                {
                    Event(Activity.LoginCancelled,"COG stopped waiting. Cancel browser sign-in in the terminal if needed.");
                    return;
                }
            }
            Event(Activity.LoginFinished,"Sign-in ended. Checking official status.");
        }
        catch{Error("Sign-in could not start. Check the installed CLI and the selected sign-in method.");}
        finally { if(!closing){CancelSignIn.Content="Cancel sign-in";ConfigureAuth();await CheckAuth();} }
    }
    private void CancelLoginClick(object sender,RoutedEventArgs e)
    {
        if(!login.IsActive){StatusBar.Text="No COG sign-in is running.";return;}
        login.Cancel();Event(Activity.LoginCancelled,"Sign-in cancellation requested.");
    }
    private async void UseKeyClick(object sender,RoutedEventArgs e)
    {
        if(Selected is not {Kind:CredentialKind.OpenAiApiKey} entry){Error("Select an OpenAI API key.");return;}
        try
        {
            if(login.IsActive || !await VerifyForAction() || caps?.Has("key via stdin")!=true)return;
            var copy=Discovery.ProbeSettings(settings,settings.CodexPath);
            if(!Confirm("Authorize official codex login --with-api-key for this Codex home?\n\n"+copy.CodexHome+
                "\n\nProgram   "+copy.CodexPath+"\n\nThis may replace current authentication. The key goes only to the selected CLI's standard input."))return;
            LoginButton.IsEnabled=false;UseKeyButton.IsEnabled=false;
            if(await Task.Run(()=>login.UseApiKey(copy,()=>vault.Reveal(entry.Id)))!=0)throw new InvalidOperationException();
            Event(Activity.LoginFinished,"API-key login finished. Verifying status.");
        }
        catch{Error("Codex did not complete API-key login.");}
        finally{if(!closing){ConfigureAuth();await CheckAuth();}}
    }
    private void LoadVault() { try { VaultList.ItemsSource = vault.List(); } catch { Error("The vault could not be decrypted. It has been preserved. Use the Windows account that created it."); } }
    private CredentialInfo? Selected => VaultList.SelectedItem as CredentialInfo;
    private void HideSecret() { if(Revealed.Text!=""){Revealed.Text="";SensitiveWindow.Protect(this,false);} revealTimer.Stop(); }
    private void ClearClipboard()
    {
        try { privateClipboard.Clear(); } catch { }
        clipboardTimer.Stop();
    }
    private void RevealClick(object sender, RoutedEventArgs e) { if (Selected is not { } entry || !Confirm("Reveal this credential on screen for 15 seconds?")) return; try { if(!SensitiveWindow.Protect(this,true)){Error("Windows capture exclusion is unavailable. The value stays hidden.");return;} Revealed.Text = vault.Reveal(entry.Id); revealTimer.Stop(); revealTimer.Start(); Event(Activity.VaultRevealed, "Secret revealed for 15 seconds or until COG loses focus."); } catch { Error("Could not unlock the selected credential."); } }
    private void CopyClick(object sender, RoutedEventArgs e)
    {
        if(Selected is not {} entry || !Confirm("Copy this credential for 30 seconds? Other applications can read and retain it."))return;
        try
        {
            ClearClipboard();privateClipboard.Write(vault.Reveal(entry.Id));clipboardTimer.Start();
            Event(Activity.VaultCopied,"Copied for 30 seconds. Other applications can retain copied values.");
        }
        catch{Error("The clipboard is unavailable.");}
    }
    private void VaultSelection(object sender, SelectionChangedEventArgs e) => HideSecret();
    private void ReplaceClick(object sender, RoutedEventArgs e) { if (Selected is not { } entry || !Confirm("Replace this stored secret? Enter its replacement and save.")) return; editing = entry.Id; CredentialLabel.Text = entry.Label; CredentialUser.Text = entry.Username; CredentialType.SelectedIndex = (int)entry.Kind; SecretInput.Clear(); EditorTitle.Text = "Replace selected credential"; }
    private void DeleteClick(object sender, RoutedEventArgs e) { if (Selected is not { } entry || !Confirm("Permanently delete this credential from COG's vault?")) return; try { vault.Delete(entry.Id); HideSecret(); ClearClipboard(); ClearEditor(); LoadVault(); Event(Activity.VaultDeleted, "Credential deleted."); } catch { Error("Could not update the vault."); } }
    private void ClearEditor() { editing = null; CredentialLabel.Clear(); CredentialUser.Clear(); SecretInput.Clear(); EditorTitle.Text = "Add a credential"; }
    private void ClearEditorClick(object sender, RoutedEventArgs e) => ClearEditor();
    private void SaveCredentialClick(object sender, RoutedEventArgs e)
    {
        try { vault.Save(new(editing ?? Guid.NewGuid(), CredentialLabel.Text.Trim(), CredentialUser.Text.Trim(), (CredentialKind)CredentialType.SelectedIndex, SecretInput.Password)); ClearEditor(); HideSecret(); LoadVault(); Event(Activity.VaultSaved, "Credential encrypted and saved."); }
        catch (InvalidOperationException) { Error("Check the service label and secret. ChatGPT passwords are not accepted."); }
        catch { Error("Could not save the encrypted vault. Existing vault data has been preserved."); }
        finally { SecretInput.Clear(); }
    }

}
