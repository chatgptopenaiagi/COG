using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using static Cog.DevelopmentSources;

namespace Cog;

public sealed record AndroidAbi(string Name,string Triple,int Api);
internal static class AndroidInventory
{
    internal static string? RootOf(string path)
    {
        if(!LocalPath(path))return null;
        for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent)
            if(dir.Name is "ndk" or "cmdline-tools" or "build-tools" or "platform-tools" or "platforms" or "system-images")
                return dir.Parent?.FullName;
        return null;
    }
    public static AndroidAbi[] Abis(string root)
    {
        string file=Path.Combine(root,"meta","abis.json");
        if(!SafeFile(file,256*1024))return [];
        try
        {
            using var doc=JsonDocument.Parse(File.ReadAllBytes(file));
            var list=new List<AndroidAbi>();
            foreach(var pair in doc.RootElement.EnumerateObject().Take(32))
            {
                string triple=pair.Value.GetProperty("llvm_triple").GetString()??"";
                if(!Regex.IsMatch(triple,@"\A[a-z0-9_]+-(?:none-)?linux-androideabi?\z|\A[a-z0-9_]+-(?:none-)?linux-android\z") ||
                   !Regex.IsMatch(pair.Name,@"\A[a-zA-Z0-9_-]{1,28}\z"))continue;
                int api=pair.Value.TryGetProperty("min_os_version",out var min)?min.GetInt32():21;
                if(api is >=16 and <=999)list.Add(new(pair.Name,triple,api));
            }
            return [..list];
        }
        catch{return [];}
    }
    internal static (string Version,string Conflict) Revision(string folder)
    {
        string source=Path.Combine(folder,"source.properties"),xml=Path.Combine(folder,"package.xml");
        string v1="",v2="";
        try
        {
            if(SafeFile(source,256*1024))
                v1=Regex.Match(File.ReadAllText(source),@"(?m)^\s*Pkg\.Revision\s*=\s*(\d+(?:\.\d+){0,4})").Groups[1].Value;
            if(SafeFile(xml,2_097_152))
            {
                using var reader=XmlReader.Create(xml,new XmlReaderSettings
                {
                    DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=2_097_152
                });
                var package=XDocument.Load(reader).Descendants().FirstOrDefault(e=>e.Name.LocalName=="localPackage");
                if(package?.Elements().FirstOrDefault(e=>e.Name.LocalName=="revision") is {} revision)
                {
                    var fields=new List<int>();
                    foreach(string part in new[]{"major","minor","micro"})
                    {
                        string? n=revision.Elements().FirstOrDefault(e=>e.Name.LocalName==part)?.Value;
                        if(n==null || !int.TryParse(n,out int number) || number<0)break;
                        fields.Add(number);
                    }
                    v2=string.Join('.',fields);
                }
            }
        }
        catch{return ("","Unreadable SDK package metadata.");}
        string Normalize(string value)=>Regex.Replace(value,@"(?:\.0)+$","");
        if(v1!="" && v2!="" && Normalize(v1)!=Normalize(v2))
            return ("",$"Conflicting package metadata. source.properties reports {v1}, package.xml reports {v2}.");
        return (v1!=""?v1:v2,"");
    }
    public static string? FromRegistry(string home)
    {
        string file=Path.Combine(home,"instruments","android-sdk.json");
        if(!SafeFile(file,4_194_304))return null;
        using var doc=JsonDocument.Parse(File.ReadAllText(file));
        return doc.RootElement.TryGetProperty("android_home",out var value)?value.GetString():null;
    }
    public static void Collect(string sdk,Action<SourceHint> add,Action<string,string> bin,CancellationToken cancel)
    {
        if(!SafeDirectory(sdk))return;
        const string origin="Android SDK metadata";
        string[] lines=Directories(Path.Combine(sdk,"cmdline-tools"));
        string entry=lines.Select(p=>Path.Combine(p,"bin","sdkmanager.bat")).OrderByDescending(p=>p.Contains(@"\latest\"))
            .FirstOrDefault(p=>SafeFile(p))??Path.Combine(sdk,"platform-tools","adb.exe");
        bool ok=SafeFile(entry);
        add(new("android-sdk",ok?entry:sdk,origin,Root:sdk,Variant:"SDK root",Package:"Android SDK",Sdk:sdk,
            Condition:ok?null:ToolCondition.Incomplete,Limitation:ok?"":"No command-line launcher or ADB was found."));
        void Package(string id,string folder,string marker,string variant="",string? version=null,string[]? abis=null)
        {
            cancel.ThrowIfCancellationRequested();
            if(!SafeDirectory(folder))return;
            var (revision,problem)=Revision(folder);
            bool valid=SafeFile(marker);
            string package=Path.GetRelativePath(sdk,folder).Replace('\\',';');
            if(!valid || id=="ndk" && abis is {Length:0})problem="Incomplete package. A required file or target manifest is missing.";
            if(revision=="" && problem=="")problem="The SDK package revision could not be established.";
            string label=version??revision;
            if(id=="system-image" && problem!="")label="";
            add(new(id,valid?marker:folder,origin,label,Root:folder,Variant:variant,Package:package,Platforms:abis,Sdk:sdk,
                Condition:problem==""?null:ToolCondition.Incomplete,Limitation:problem,
                Action:problem==""?"":"Review "+package+" with the Android SDK manager. Leave other versions installed."));
        }
        foreach(string dir in lines)
        {
            Package("cmdline-tools",dir,Path.Combine(dir,"bin","sdkmanager.bat"),Path.GetFileName(dir));
            bin(Path.Combine(dir,"bin"),origin);
        }
        string platformTools=Path.Combine(sdk,"platform-tools");
        Package("platform-tools",platformTools,Path.Combine(platformTools,"adb.exe"));
        bin(platformTools,origin);bin(Path.Combine(sdk,"emulator"),origin);
        foreach(string b in Directories(Path.Combine(sdk,"build-tools")))
        {
            Package("build-tools",b,Path.Combine(b,"d8.bat"),Path.GetFileName(b));
            bin(b,origin);
        }
        foreach(string p in Directories(Path.Combine(sdk,"platforms")))
        {
            string level=Regex.Match(Path.GetFileName(p),@"^android-(\d+(?:\.\d+)?)$").Groups[1].Value;
            Package("platform",p,Path.Combine(p,"android.jar"),"API "+level,level);
        }
        foreach(string p in Directories(Path.Combine(sdk,"system-images")))
            foreach(string tag in Directories(p))
                foreach(string arch in Directories(tag))
                    Package("system-image",arch,Path.Combine(arch,"system.img"),Path.GetFileName(p)+" • "+Path.GetFileName(arch),
                        abis:[Path.GetFileName(arch)]);
        foreach(string folder in Directories(Path.Combine(sdk,"cmake")))
        {
            string tools=Path.Combine(folder,"bin");
            Package("android-cmake",folder,Path.Combine(tools,"cmake.exe"),"Android SDK",Path.GetFileName(folder));
            Package("android-ninja",folder,Path.Combine(tools,"ninja.exe"),"Android SDK");
        }
        foreach(string folder in Directories(Path.Combine(sdk,"ndk")).Append(Path.Combine(sdk,"ndk-bundle")))
        {
            if(!SafeDirectory(folder))continue;
            string marker=Directories(Path.Combine(folder,"toolchains","llvm","prebuilt"))
                .Where(h=>Path.GetFileName(h).StartsWith("windows-",StringComparison.OrdinalIgnoreCase))
                .Select(h=>Path.Combine(h,"bin","clang.exe")).FirstOrDefault(p=>SafeFile(p))??Path.Combine(folder,".missing-compiler");
            string label=Path.GetFileName(folder);
            Package("ndk",folder,marker,"Android NDK",Regex.IsMatch(label,@"^\d+(\.\d+){2,3}$")?label:null,
                Abis(folder).Select(a=>a.Name).ToArray());
            if(SafeFile(marker))bin(Path.GetDirectoryName(marker)!,origin);
        }
    }
}
