using System.Text.RegularExpressions;

namespace Cog;

public sealed partial class ReleaseCatalog
{
    // Android's SDK shim and the WinGet package can both download another
    // executable on first use. Fetch Google's full runtime and its own digest.
    const string AndroidFeed="https://dl.google.com/android/cli/";
    const string AndroidNotes="https://developer.android.com/tools/agents/android-cli/release-notes";
    const string AndroidFile="/windows_x86_64/android-cli.exe";
    public static string AndroidVersion(string notes)=>
        Regex.Matches(notes,@"(?m)^## Version (\d{1,5}\.\d{1,5}\.\d{1,8}) \([A-Za-z]+ \d{4}\)\s*$",
            RegexOptions.NonBacktracking).Select(m=>m.Groups[1].Value).OrderByDescending(Version.Parse)
            .FirstOrDefault()??throw new InvalidDataException("Google's Android CLI release listing changed. Choose a published version.");
    async Task<PackageRelease> AndroidCli(string requested,CancellationToken cancel)
    {
        string version=requested==""?AndroidVersion(await transport.Text(AndroidNotes+".md",cancel,1_048_576)):Tools.Version(requested);
        var url=new Uri(AndroidFeed+version+AndroidFile);
        async Task<string> Hash(string tag)=>PackageTransport.Digest("sha256:"+
            (await transport.Text(AndroidFeed+tag+AndroidFile+".sha256",cancel,4096)).Trim());
        string digest=await Hash(version);
        if(requested=="" && digest!=await Hash("latest"))
            throw new InvalidDataException("Google's release notes and current Android CLI checksum disagree. Retry later or select an exact version.");
        return new(ToolId.Android,version,"Google Android CLI","Google.AndroidCLI",PackageFormat.Executable,
            [new("android-cli.exe",url,digest,await transport.Length(url,cancel),"Google SHA-256 + Google Authenticode")],AndroidNotes);
    }
    async Task<PackageRelease> Dart(string requested,CancellationToken cancel)
    {
        const string folder="https://storage.googleapis.com/dart-archive/channels/stable/release/";
        string version=Tools.Version(requested==""?Value(await transport.Json(folder+"latest/VERSION",cancel),"version"):requested);
        string name="dartsdk-windows-x64-release.zip";
        var url=new Uri(folder+version+"/sdk/"+name);
        var checksum=await transport.Text(url.AbsoluteUri+".sha256sum",cancel,4096);
        var match=Regex.Match(checksum.Trim(),@"\A([a-fA-F0-9]{64})\s+\*?"+Regex.Escape(name)+@"\z");
        if(!match.Success)throw new InvalidDataException("Missing or unexpected Dart SDK checksum.");
        return new(ToolId.Dart,version,"Google Dart archive","Dart SDK",PackageFormat.Zip,
            [new(name,url,PackageTransport.Digest("sha256:"+match.Groups[1].Value),await transport.Length(url,cancel),"Dart archive SHA-256")],
            "https://dart.dev/get-dart/archive");
    }
}
