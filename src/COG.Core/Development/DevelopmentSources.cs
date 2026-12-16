using Microsoft.Win32;
using System.IO.Enumeration;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cog;

internal sealed record SourceHint(string Id,string Path,string Origin,string Version="",string Hash="",string Root="",
    string Variant="",Ownership Owner=Ownership.Unknown,bool Chosen=false,string Package="",string[]? Platforms=null,
    ToolCondition? Condition=null,string Limitation="",string Action="",string? Sdk=null);
internal static class DevelopmentSources
{
    internal static readonly Dictionary<string,string[]> Map=DevelopmentCatalog.Items.Values
        .SelectMany(v=>v.Names.Where(n=>!n.Contains('*')).Select(n=>(n,v.Id))).GroupBy(p=>p.n,Discovery.Paths)
        .ToDictionary(g=>g.Key,g=>g.Select(p=>p.Id).ToArray(),Discovery.Paths);
    static readonly (string Name,string Id)[] Patterns=DevelopmentCatalog.Items.Values
        .SelectMany(v=>v.Names.Where(n=>n.Contains('*')).Select(n=>(n,v.Id))).ToArray();
    public static bool LocalPath(string? file)
    {
        try
        {
            if(string.IsNullOrEmpty(file) || !Path.IsPathFullyQualified(file) || file.StartsWith(@"\\") ||
                Path.GetPathRoot(file)?.Length!=3 || file.AsSpan(2).Contains(':') ||
                file.IndexOfAny(Path.GetInvalidPathChars())>=0)return false;
            var drive=new DriveInfo(Path.GetPathRoot(file)!);
            return drive.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Ram && drive.IsReady;
        }
        catch{return false;}
    }
    internal static bool SafeDirectory(string? folder)
    {
        if(!LocalPath(folder))return false;
        try
        {
            for(var current=new DirectoryInfo(folder!);current!=null;current=current.Parent)
                if(!current.Exists || current.Attributes.HasFlag(FileAttributes.ReparsePoint))return false;
            return true;
        }
        catch{return false;}
    }
    internal static bool SafeFile(string? path,long max=long.MaxValue)
    {
        try
        {
            if(!LocalPath(path) || !SafeDirectory(Path.GetDirectoryName(path)))return false;
            var file=new FileInfo(path!);
            return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) && file.Length<=max;
        }
        catch{return false;}
    }
    public static string IdFor(string name,string path)
    {
        string id=name switch
        {
            _ when name.StartsWith("xampp-",StringComparison.Ordinal) && name!="xampp-dashboard"=>LocalWebProvider.Alias(name[6..]),
            "mysql" when LocalWebProvider.MariaDb(path)=>"mariadb",
            "mysql-server" when LocalWebProvider.MariaDb(path)=>"mariadb-server",
            "vs-insiders" or "vs-community" or "vs-professional" or "vs-enterprise"=>"vs","vs-buildtools"=>"buildtools",
            "vcvars64"=>"vsenv","kotlinc"=>"kotlin","cargo-clippy"=>"clippy","java21"=>"java","javac21"=>"javac","jar21"=>"jar",
            "anaconda-python"=>"python","ndk"=>"ndk","dotnet-recovery"=>"dotnet","sqlite-android-host"=>"sqlite",
            _ when name.StartsWith("python",StringComparison.Ordinal)=>"python",
            _ when name.StartsWith("platform-",StringComparison.Ordinal)=>"",
            _ when name.EndsWith("-recovery",StringComparison.Ordinal)=>name[..^9],
            _=>name
        };
        if(id is "cmake" or "ninja" && path.Contains(@"\cmake\",StringComparison.OrdinalIgnoreCase) &&
           path.Contains(@"\Android\",StringComparison.OrdinalIgnoreCase))return "android-"+id;
        return id;
    }
    internal static IEnumerable<string> Ids(string path)
    {
        string name=Path.GetFileName(path);
        if(Map.TryGetValue(name,out var exact))
            foreach(string id in exact)yield return IdFor(id,path);
        if(Path.GetExtension(name).ToLowerInvariant() is ".dll" or ".jar" or ".pyd" || name.StartsWith("tomcat",StringComparison.OrdinalIgnoreCase))
            foreach(var pair in Patterns)
                if(FileSystemName.MatchesSimpleExpression(pair.Name,name,true))yield return pair.Id;
    }
    public static string[] Directories(string root,int maximum=128)
    {
        try
        {
            if(!SafeDirectory(root))return [];
            return Directory.EnumerateDirectories(root,"*",new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true})
                .Take(maximum).ToArray();
        }
        catch{return [];}
    }
    public static string[] EnvironmentPaths(EnvironmentVariableTarget scope)=>
        (Environment.GetEnvironmentVariable("PATH",scope)??"").Split(';',StringSplitOptions.RemoveEmptyEntries)
            .Select(s=>Environment.ExpandEnvironmentVariables(s.Trim().Trim('"'))).Where(LocalPath)
            .Select(Path.TrimEndingDirectorySeparator).Distinct(Discovery.Paths).ToArray();
    public static IEnumerable<SourceHint> Registry(string home)
    {
        string file=Path.Combine(home,"instruments","universal-development-infrastructure.json");
        if(!SafeFile(file,8_388_608))yield break;
        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        using var text=new StreamReader(stream);
        using var data=JsonDocument.Parse(text.ReadToEnd());
        var root=data.RootElement;
        if(root.GetProperty("schema_version").ToString()!="1")throw new InvalidDataException("Unsupported external registry format.");
        static string Read(JsonElement row,string key)=>row.ValueKind==JsonValueKind.Object &&
            row.TryGetProperty(key,out var value) && value.ValueKind==JsonValueKind.String?value.GetString()!:"";
        foreach(var row in root.GetProperty("instruments").EnumerateArray())
        {
            string path=Read(row,"executable_path");
            if(!LocalPath(path))continue;
            string key=Read(row,"id");
            string id=IdFor(key,path);
            if(!DevelopmentCatalog.Items.ContainsKey(id) || !ValidMapping(id,path))continue;
            string variant=id=="python" && key=="anaconda-python"?"Conda":key.StartsWith("xampp-",StringComparison.Ordinal)?"XAMPP • "+key[6..]:"";
            var version=CleanVersion(Read(row,"verified_version"));
            string hash=Read(row,"executable_sha256");
            string folder=Read(row,"installation_root");
            yield return new(id,path,"Universal registry",version,hash,LocalPath(folder)?folder:"",variant);
            if(row.TryGetProperty("known_alternative_installations",out var alternatives) && alternatives.ValueKind==JsonValueKind.Array)
                foreach(var alternative in alternatives.EnumerateArray().Take(256))
                {
                    string other=alternative.ValueKind==JsonValueKind.String?alternative.GetString()!:Read(alternative,"executable_path");
                    if(!LocalPath(other) || !Ids(other).Contains(id))continue;
                    yield return new(id,other,"Registry alternative",CleanVersion(Read(alternative,"verified_version")));
                }
        }
        if(root.TryGetProperty("locations",out var locations))
            foreach(string item in new[]{"cargoHome","rustupHome","androidHome","flutterRoot","vsRoot","javaHome","java21Home"})
            {
                string path=Read(locations,item);
                if(LocalPath(path))yield return new("@"+item,path,"Universal registry");
            }
    }
    internal static bool ValidMapping(string id,string path)
    {
        string name=Path.GetFileName(path).ToLowerInvariant();
        if(name=="index.php" && id is "php-admin" or "xampp-dashboard")
            return Path.GetFileName(Path.GetDirectoryName(path))?.ToLowerInvariant() is "phpmyadmin" or "adminer" or "dashboard";
        if(name=="__init__.py" && id=="python-db")
            return Path.GetFileName(Path.GetDirectoryName(path))?.ToLowerInvariant() is "pymysql" or "psycopg";
        return Ids(path).Contains(id) || (id,name) is ("buildtools","vsdevcmd.bat") or ("devtools","dart.bat")
            or ("android-ninja","ninja.exe") or ("android-cmake","cmake.exe") or ("ndk","clang.exe")
            or ("gcc","x86_64-w64-mingw32-gcc.exe") or ("npm","npm.ps1") or ("codex","codex.js")
            or ("app-server" or "mcp","codex.cmd" or "codex.exe" or "codex.ps1")
            or ("android-sdk","sdkmanager.bat" or "adb.exe");
    }
    public static string CleanVersion(string value)=>Regex.Match(value,@"(?<!\d)\d{1,7}(?:\.\d{1,10}){1,5}(?:[-+][\w.-]{1,28})?").Value;
    public static void Applications(Action<string,string> folder,Action<SourceHint> add)
    {
        foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})
            foreach(var hive in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})
            {
                using var basis=RegistryKey.OpenBaseKey(hive,view);
                try
                {
                    using var apps=basis.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                    foreach(string id in apps?.GetSubKeyNames()??[])
                    {
                        using var row=apps!.OpenSubKey(id);
                        if(row?.GetValue("InstallLocation") is string path &&
                            row.GetValue("DisplayName") is string name && Regex.IsMatch(name,
                            @"(?i)Python|Visual Studio|C\+\+|PowerShell|Git|CUDA|NVIDIA|Java|JDK|Kotlin|Android|LLVM|CMake|\.NET|Node\.js|Rust|Go Programming|Anaconda|Miniconda|PostgreSQL|SQL Server|MySQL|MariaDB|Julia|OpenSSH|WSL|Docker|Podman|Web Server|Apache|PHP|XAMPP|R for Windows|Ruby|Flutter|ODBC|Ollama|Zed"))
                            folder(path.Trim('"'),"Installed applications");
                    }
                    using var paths=basis.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
                    foreach(string entry in paths?.GetSubKeyNames()??[])
                    {
                        if(!Map.ContainsKey(entry))continue;
                        using var key=paths!.OpenSubKey(entry);
                        if(key?.GetValue("") is string file)foreach(string id in Ids(file.Trim('"')))add(new(id,file.Trim('"'),"Registered application"));
                    }
                    using var python=basis.OpenSubKey(@"SOFTWARE\Python\PythonCore");
                    foreach(var name in python?.GetSubKeyNames()??[])
                    {
                        using var key=python!.OpenSubKey(name+@"\InstallPath");
                        if(key?.GetValue("") is string path)folder(path,"Python registration");
                    }
                    using var odbc=basis.OpenSubKey(@"SOFTWARE\ODBC\ODBCINST.INI");
                    foreach(var name in odbc?.GetSubKeyNames()??[])
                    {
                        using var driver=odbc!.OpenSubKey(name);
                        if(driver?.GetValue("Driver") is string file)
                        {
                            // Registry32 system32 paths are redirected only inside a 32-bit process.
                            if(view==RegistryView.Registry32 && Environment.Is64BitOperatingSystem &&
                               file.StartsWith(Environment.SystemDirectory+"\\",StringComparison.OrdinalIgnoreCase))
                                file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),Path.GetFileName(file));
                            add(new("odbc",file,"ODBC registration",Variant:view.ToString()));
                        }
                    }
                    using var kits=basis.OpenSubKey(@"SOFTWARE\Microsoft\Windows Kits\Installed Roots");
                    if(kits?.GetValue("KitsRoot10") is string kit)
                        foreach(string bin in Directories(Path.Combine(kit,"bin")))
                            foreach(string arch in new[]{"x64","x86","arm64"})folder(Path.Combine(bin,arch),"Windows SDK inventory");
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException){}
            }
    }
}
