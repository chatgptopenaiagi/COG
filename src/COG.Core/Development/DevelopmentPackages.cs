using System.Text.RegularExpressions;
using static Cog.DevelopmentSources;

namespace Cog;

public sealed partial class DevelopmentDiscovery
{
    sealed partial class Search
    {
        void CollectPackages()
        {
            foreach(string root in vsRoots.ToArray())
            {
                if(!SafeDirectory(root))continue;
                string edition=Path.GetFileName(root);
                foreach(string child in new[]{@"Common7\IDE",@"Common7\Tools",@"VC\Auxiliary\Build",@"MSBuild\Current\Bin",
                    @"MSBuild\Current\Bin\amd64",@"Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin",
                    @"Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja",@"VC\Tools\Llvm\x64\bin"})
                    Folder(Path.Combine(root,child),"Visual Studio • "+edition);
                foreach(string compiler in Directories(Path.Combine(root,"VC","Tools","MSVC")))
                    foreach(string arch in new[]{"x64","x86","arm64","arm64ec"})
                        Folder(Path.Combine(compiler,"bin",Tools.Platform=="arm64"?"Hostarm64":"Hostx64",arch),"MSVC • "+edition);
                string vs=Path.Combine(root,"Common7","Tools","VsDevCmd.bat");
                if(edition.Equals("BuildTools",StringComparison.OrdinalIgnoreCase) && SafeFile(vs))
                    Add(new("buildtools",vs,"Visual Studio",Root:root,Variant:edition));
            }
            foreach(string sdk in sdks.ToArray())AndroidInventory.Collect(sdk,Add,Folder,cancel);
            if(request.Mode!=ScanMode.Custom)
            {
                string avds=Environment.GetEnvironmentVariable("ANDROID_AVD_HOME")??Path.Combine(User,".android","avd");
                foreach(var dir in Directories(avds))
                {
                    if(!dir.EndsWith(".avd",StringComparison.OrdinalIgnoreCase))continue;
                    string path=Path.Combine(dir,"config.ini");
                    if(SafeFile(path))Add(new("avd",path,"Android virtual device",Variant:"Local definition"));
                }
            }
            foreach(var root in pythonRoots.ToArray())
            {
                Folder(Path.Combine(root,"Scripts"),"Python scripts");
                Folder(Path.Combine(root,"Library","bin"),"Python environment");
                string packages=Path.Combine(root,"Lib","site-packages");
                foreach(string sub in new[]{@"torch\lib",@"onnxruntime\capi",@"nvidia\cudnn\bin",@"tensorrt_libs"})
                    Folder(Path.Combine(packages,sub),"Python libraries");
            }
            foreach(var root in dotnetRoots.ToArray())
            {
                foreach(string sdk in Directories(Path.Combine(root,"sdk")))
                {
                    string path=Path.Combine(sdk,"dotnet.dll");
                    if(SafeFile(path))Add(new("dotnet-sdk",path,".NET SDK metadata",Path.GetFileName(sdk),Root:root));
                }
                foreach(string family in Directories(Path.Combine(root,"shared")))
                    foreach(string runtime in Directories(family))
                    {
                        string path=Path.Combine(runtime,Path.GetFileName(family)+".deps.json");
                        if(SafeFile(path))Add(new("dotnet-runtime",path,".NET runtime",Path.GetFileName(runtime),
                            Root:root,Variant:Path.GetFileName(family)));
                    }
            }
            foreach(string root in flutterRoots.ToArray())
            {
                Folder(Path.Combine(root,"bin"),"Flutter SDK");
                string dart=Path.Combine(root,"bin","cache","dart-sdk");
                Folder(Path.Combine(dart,"bin"),"Flutter Dart SDK");
                string dev=Path.Combine(dart,"bin","resources","devtools","index.html");
                if(SafeFile(dev))Add(new("devtools",dev,"Dart SDK",Root:dart,Variant:"Flutter"));
            }
            Rust();
            // The CLI is the host, not evidence that a particular subcommand is operational.
            foreach(var choice in hints.Values.Where(t=>t.Id=="codex" && t.Variant!="ACP dependency")
                .OrderByDescending(t=>t.Chosen).ThenByDescending(t=>t.Hash.Length).ThenBy(t=>t.Path,Discovery.Paths).Take(1).ToArray())
                foreach(string id in new[]{"app-server","mcp"})
                    Add(choice with {Id=id,Variant="CLI interface",Limitation="Use Verify to check the selected CLI command."});
        }
        void Rust()
        {
            foreach(string cargo in cargoRoots.ToArray())
            {
                string bin=Path.Combine(cargo,"bin");
                string manager=Path.Combine(bin,"rustup.exe");
                if(!SafeFile(manager))continue;
                Folder(bin,"Rustup");
                var reference=hints.GetValueOrDefault(DevelopmentTool.Identity("rustup",manager));
                string? home=reference is {Root.Length:>0} && SafeDirectory(Path.Combine(reference.Root,"toolchains"))?
                    reference.Root:rustRoots.FirstOrDefault(p=>SafeFile(Path.Combine(p,"settings.toml")));
                if(home==null)continue;
                rustConfig[bin]=home;
                string config=Path.Combine(home,"settings.toml");
                if(SafeFile(config,512*1024))
                {
                    string channel=Regex.Match(File.ReadAllText(config),@"(?m)^\s*default_toolchain\s*=\s*""([A-Za-z0-9._-]{1,112})""").Groups[1].Value;
                    if(channel.Length>0)rustChannels[bin]=channel;
                }
                foreach(var spec in DevelopmentCatalog.Items.Values.Where(s=>s.Activation==ActivationKind.Rustup && s.Id!="rustup"))
                    foreach(string name in spec.Names)
                    {
                        string file=Path.Combine(bin,name);
                        if(DevelopmentIdentity.RustupLink(file))Add(new(spec.Id,file,"Rustup proxy",Hash:reference?.Hash??"",
                            Variant:"Rustup proxy",Root:home));
                    }
            }
            foreach(string root in rustRoots.ToArray())
                foreach(string toolkit in Directories(Path.Combine(root,"toolchains")))
                {
                    Folder(Path.Combine(toolkit,"bin"),"Rust toolchain");
                    foreach(string platform in Directories(Path.Combine(toolkit,"lib","rustlib")))
                    {
                        string triple=Path.GetFileName(platform);
                        if(!Regex.IsMatch(triple,@"^[a-zA-Z0-9_]+-[a-zA-Z0-9_-]+$"))continue;
                        var library=Path.Combine(platform,"lib");
                        if(!SafeDirectory(library))continue;
                        try
                        {
                            var file=Directory.EnumerateFiles(library,"libcore-*.rlib").FirstOrDefault();
                            if(file!=null)Add(new("rust-target",file,"Rust target library",Root:toolkit,Variant:triple,Platforms:[triple]));
                        }
                        catch(UnauthorizedAccessException){}
                    }
                }
        }
    }
}
