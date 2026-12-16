using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Cog;

public static class AndroidTools
{
    public static string PrivateSdk(string profileRoot)=>Path.Combine(profileRoot,"sdks","android");
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern uint GetShortPathName(string path,StringBuilder buffer,uint length);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern uint GetLongPathName(string path,StringBuilder buffer,uint length);
    // The full Windows CLI passes its own path to the embedded JVM as an ANSI option.
    // Never create a link, change the machine code page or guess an 8.3 alias.
    internal static string RuntimeName(string path)
    {
        if(path.All(c=>c<128) || !DevelopmentSources.SafeFile(path))return path;
        var shortName=new StringBuilder(32768);
        var fullName=new StringBuilder(32768);
        if(GetShortPathName(path,shortName,32768) is 0 or >=32768 || shortName.ToString().Any(c=>c>127) ||
            GetLongPathName(shortName.ToString(),fullName,32768) is 0 or >=32768 ||
            !Discovery.Paths.Equals(Path.GetFullPath(path),fullName.ToString()))return path;
        return shortName.ToString();
    }
    // The launcher included with cmdline-tools may fetch another executable
    // even for --version. Prefer the already installed, signed full application.
    public static bool Downloader(string path)=>
        Path.GetFileName(path).Equals("android.exe",StringComparison.OrdinalIgnoreCase) &&
        (path.Contains(@"\cmdline-tools\",StringComparison.OrdinalIgnoreCase) ||
         File.Exists(path) && new FileInfo(path).Length<16*1024*1024);
    public static string UserBinary=>Path.Combine(
        Environment.GetEnvironmentVariable("ANDROID_USER_HOME") is {} dir && DevelopmentSources.SafeDirectory(dir)?
            dir:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".android"),
        "bin","android-cli.exe");
    public static bool SupportsInstall(string help)=>help.Contains("android sdk install",StringComparison.OrdinalIgnoreCase) &&
        new[]{"--sdk=","--no-downgrade","--ignore-outdated-xmls"}.All(s=>help.Contains(s,StringComparison.Ordinal));
    public static string[] InstallArguments(string sdk,string package)
    {
        if(!DevelopmentSources.LocalPath(sdk) ||
            !Regex.IsMatch(package,@"\A(?:cmdline-tools;latest|platform-tools|platforms;android-\d{1,3}(?:\.\d+)?|(?:ndk|build-tools|cmake);\d+(?:\.\d+){1,3}|system-images;android-\d{1,3}(?:\.\d+)?;[a-z0-9_]{2,52};[a-z0-9_-]{2,32})\z"))
            throw new InvalidDataException("Review the Android SDK path and selected package.");
        return ["--no-metrics","--sdk="+sdk,"sdk","install","--no-downgrade","--ignore-outdated-xmls",package.Replace(';','/')];
    }
    internal static void Isolate(ProcessStartInfo info,string scratch)
    {
        if(Downloader(info.FileName))
            throw new InvalidOperationException("This is an Android downloader. Select the full Android CLI in Installation Center.");
        info.FileName=RuntimeName(info.FileName);
        JvmPath.Isolate(info);
        foreach(string key in info.Environment.Keys.Where(k=>k.StartsWith("ANDROID_",StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(key);
        info.Environment["ANDROID_USER_HOME"]=Path.Combine(scratch,"android-user");
        info.Environment["ANDROID_HOME"]=Path.Combine(scratch,"sdk");
        info.Environment["HOME"]=info.Environment["USERPROFILE"]=scratch;
    }
}
