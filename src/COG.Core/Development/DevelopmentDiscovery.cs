using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Cog.DevelopmentSources;

namespace Cog;

public sealed partial class DevelopmentDiscovery(string profileRoot):IInstrumentDiscovery
{
    readonly DevelopmentRegistry registry=new(profileRoot);
    readonly InstallStore installations=new(profileRoot);
    public Task<ScanResult> Discover(ScanRequest request,IProgress<ScanProgress>? progress,CancellationToken cancel)=>
        Task.Run(async ()=>
        {
            var state=registry.Load();
            var notes=new List<string>();
            InstallIndex index;
            try{index=installations.Load();}
            catch{index=new();notes.Add("The installation inventory needs recovery. Other sources are still available.");}
            var search=new Search(request,progress,cancel,notes,profileRoot);
            return await search.Read(state,index);
        },cancel);
    public DevelopmentState Commit(ScanResult result)
    {
        var state=registry.Load();
        if(state.Revision!=result.BaselineRevision)throw new InvalidOperationException("Another scan or settings change finished first. Refresh before saving.");
        state.Instruments=[..result.Instruments];
        registry.Save(state,$"Scanned {result.Visited} locations. {result.Instruments.Length} instrument records.");
        return state;
    }
    sealed partial class Search(ScanRequest request,IProgress<ScanProgress>? progress,CancellationToken cancel,List<string> notes,string profileRoot)
    {
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly Dictionary<string,SourceHint> hints=new();
        readonly Dictionary<string,int> pathOrder=new(Discovery.Paths);
        readonly HashSet<string> visited=new(Discovery.Paths);
        readonly HashSet<string> sdks=new(Discovery.Paths);
        readonly HashSet<string> rustRoots=new(Discovery.Paths);
        readonly HashSet<string> vsRoots=new(Discovery.Paths);
        readonly HashSet<string> dotnetRoots=new(Discovery.Paths);
        readonly HashSet<string> pythonRoots=new(Discovery.Paths);
        readonly HashSet<string> flutterRoots=new(Discovery.Paths);
        readonly HashSet<string> cargoRoots=new(Discovery.Paths);
        readonly Dictionary<string,string> rustConfig=new(Discovery.Paths);
        readonly Dictionary<string,string> rustChannels=new(Discovery.Paths);
        static string User=>Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        static string Programs=>Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        static string Local=>Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static string ProgramX86=>Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        public async Task<ScanResult> Read(DevelopmentState state,InstallIndex index)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report(new(0,0,"Reading locations"));
            var old=state.Instruments.ToDictionary(t=>t.Key);
            if(request.Mode==ScanMode.Custom)
            {
                if(!SafeDirectory(request.Folder) || Path.GetPathRoot(request.Folder)==Path.TrimEndingDirectorySeparator(request.Folder))
                    throw new InvalidDataException("Choose a local tool folder. Drives and linked folders are excluded.");
                Walk(request.Folder,Math.Clamp(request.Depth,0,12),"Selected directory");
            }
            else
            {
                CollectManaged(index);
                string sdk=AndroidTools.PrivateSdk(profileRoot);
                if(SafeDirectory(sdk))sdks.Add(sdk);
                if(SafeFile(request.PreferredCli))
                    Add(new("codex",request.PreferredCli,"Selected CLI",Chosen:true));
                if(!LocalData.PrivateTools)
                {
                    ReadEnvironment();
                    if(SafeFile(AndroidTools.UserBinary))Add(new("android",AndroidTools.UserBinary,"Android CLI installation"));
                    if(request.Mode!=ScanMode.Quick)await Standard();
                }
                if(SafeDirectory(request.Project))Project();
            }
            if(request.Mode!=ScanMode.Quick)CollectPackages();
            foreach(var pair in hints.Where(p=>p.Value.Id=="android-sdk").ToArray())
            {
                var match=hints.GetValueOrDefault(DevelopmentTool.Identity("sdkmanager",pair.Value.Path));
                if(match is {Hash.Length:64})hints[pair.Key]=pair.Value with {Hash=match.Hash,Chosen=true};
            }
            if(request.Mode==ScanMode.Custom)
                foreach(string folder in EnvironmentPaths(EnvironmentVariableTarget.Process))
                    pathOrder.TryAdd(Path.GetFullPath(folder),pathOrder.Count);
            // Retain every existing alternative and identify disappearing files, even for narrow scans.
            foreach(var item in state.Instruments)
                if(!hints.ContainsKey(item.Key))
                {
                    if(request.Mode!=ScanMode.Standard && request.Mode!=ScanMode.Advanced &&
                       item.Source!="Imported location" && item.Condition!=ToolCondition.Untested)continue;
                    Add(new(item.Id,item.Path,item.Source,Root:item.Root,Variant:item.Variant,Owner:item.Owner,
                        Chosen:item.Preferred,Package:item.Package,Sdk:item.Sdk));
                }
            var selected=hints.ToArray();
            int complete=0;
            progress?.Report(new(visited.Count,selected.Length,"Checking file identity"));
            var values=new DevelopmentTool[selected.Length];
            await Parallel.ForEachAsync(Enumerable.Range(0,selected.Length),new ParallelOptions
                {CancellationToken=cancel,MaxDegreeOfParallelism=3},async (i,token)=>
            {
                var pair=selected[i];
                old.TryGetValue(pair.Key,out var previous);
                var hint=pair.Value;
                var meta=await DevelopmentIdentity.Observe(hint,previous,index,request.Mode,token);
                if(meta.Definition.Activation==ActivationKind.Rustup)
                {
                    string bin=Path.GetDirectoryName(meta.Path)!;
                    if(rustConfig.TryGetValue(bin,out var home))
                    {
                        string toolkit=rustChannels.GetValueOrDefault(bin,"");
                        meta=meta with {EnvironmentRoot=home,Variant=toolkit!=""?"Rustup proxy • "+toolkit:"Rustup proxy"};
                    }
                    else if(meta.Path.Contains(@"\toolchains\",StringComparison.OrdinalIgnoreCase))
                        meta=meta with {Variant="Toolchain • "+Path.GetFileName(Path.GetDirectoryName(bin))};
                }
                values[i]=meta;
                int count=Interlocked.Increment(ref complete);
                if(count%10==0)progress?.Report(new(visited.Count,count,$"Checking identity   {count} / {selected.Length}"));
            });
            var ordered=Rank(values.Concat(old.Values.Where(t=>!hints.ContainsKey(t.Key))),pathOrder);
            InvalidateDependents(ordered);
            return new(ordered,notes.Distinct().ToArray(),state.Revision,visited.Count,clock.Elapsed);
        }
        void Add(SourceHint candidate)
        {
            cancel.ThrowIfCancellationRequested();
            if(!LocalPath(candidate.Path) || Discovery.IsAlias(candidate.Path) || !DevelopmentCatalog.Items.ContainsKey(candidate.Id))return;
            if(hints.Count>=12000){if(!notes.Contains("Record limit reached. Narrow your scan."))notes.Add("Record limit reached. Narrow your scan.");return;}
            string path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate.Path));
            var item=candidate with {Path=path};
            string key=DevelopmentTool.Identity(item.Id,path);
            if(hints.TryGetValue(key,out var existing))
            {
                // Metadata may augment a trusted path, but must never override a managed receipt.
                bool primary=item.Owner==Ownership.CogManaged || existing.Owner!=Ownership.CogManaged &&
                    (item.Hash!="" && existing.Hash=="" || item.Chosen && !existing.Chosen);
                var a=primary?item:existing;var b=primary?existing:item;
                hints[key]=a with
                {
                    Version=a.Version!=""?a.Version:b.Version,Hash=a.Hash!=""?a.Hash:b.Hash,
                    Root=b.Sdk!=null && b.Root!=""?b.Root:a.Root!=""?a.Root:b.Root,
                    Package=a.Package!=""?a.Package:b.Package,Variant=a.Variant!=""?a.Variant:b.Variant,
                    Sdk=a.Sdk??b.Sdk,Platforms=a.Platforms??b.Platforms,Chosen=a.Chosen || b.Chosen,
                    Condition=a.Condition??b.Condition,Limitation=a.Limitation!=""?a.Limitation:b.Limitation,
                    Action=a.Action!=""?a.Action:b.Action,Owner=a.Owner==Ownership.Unknown?b.Owner:a.Owner
                };
                return;
            }
            hints[key]=item;
            string folder=Path.GetDirectoryName(path)??path;
            string root=Path.GetDirectoryName(folder)??folder;
            switch(item.Id)
            {
                case "flutter":flutterRoots.Add(root);break;
                case "python":
                    pythonRoots.Add(Path.GetFileName(folder).Equals("Scripts",StringComparison.OrdinalIgnoreCase)?root:folder);
                    break;
                case "dotnet":dotnetRoots.Add(folder);break;
                case "rustup":cargoRoots.Add(root);if(LocalPath(item.Root) && Directory.Exists(Path.Combine(item.Root,"toolchains")))rustRoots.Add(item.Root);break;
                case "vs" or "cl" or "buildtools" or "vsenv" or "msbuild":
                    if(FindVsRoot(path) is {} vs)vsRoots.Add(vs);break;
                case "android" or "sdkmanager" or "adb" or "ndk":
                    if(AndroidInventory.RootOf(path) is {} sdk)sdks.Add(sdk);break;
            }
        }
        void Files(string path,string origin,Ownership owner=Ownership.Unknown)
        {
            if(!SafeFile(path))return;
            foreach(string id in Ids(path))Add(new(id,path,origin,Owner:owner));
        }
        void Folder(string folder,string origin)=>Folder(folder,origin,Ownership.Unknown);
        void Folder(string folder,string origin,Ownership owner)
        {
            cancel.ThrowIfCancellationRequested();
            if(visited.Count>=16000 || !SafeDirectory(folder) ||
               !visited.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))))return;
            if(visited.Count%32==0)progress?.Report(new(visited.Count,hints.Count,"Reading directories"));
            try
            {
                int count=0;
                foreach(string file in Directory.EnumerateFiles(folder,"*",new EnumerationOptions
                    { AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true }))
                {
                    if(++count>20000){notes.Add("A very large folder was only partially scanned.");break;}
                    foreach(string id in Ids(file))Add(new(id,file,origin,Owner:owner));
                }
                if(Directory.Exists(Path.Combine(folder,"cmdline-tools")) || Directory.Exists(Path.Combine(folder,"platform-tools")))sdks.Add(folder);
                if(Directory.Exists(Path.Combine(folder,"toolchains")) && File.Exists(Path.Combine(folder,"settings.toml")))rustRoots.Add(folder);
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){notes.Add("Some directories were inaccessible and were skipped.");}
        }
        void Root(string directory,string source)
        {
            if(!SafeDirectory(directory))return;
            Folder(directory,source);
            if(SafeFile(Path.Combine(directory,"xampp-control.exe")))
                foreach(string child in new[]{@"apache\bin",@"mysql\bin","php",@"php\ext",@"tomcat\bin",@"tomcat\lib",@"perl\bin","sendmail"})
                    Folder(Path.Combine(directory,child),"XAMPP components");
            foreach(string child in new[]{"bin","Scripts","cmd","Library\\bin","jbr\\bin","condabin","include","bin\\x64"})
                Folder(Path.Combine(directory,child),source);
            if(Directory.Exists(Path.Combine(directory,"conda-meta")))
            {
                string dist=directory.Contains("miniconda",StringComparison.OrdinalIgnoreCase)?"miniconda":"anaconda";
                if(File.Exists(Path.Combine(directory,"Scripts","conda.exe")))
                    Add(new(dist,Path.Combine(directory,"Scripts","conda.exe"),source,Root:directory,Variant:"Conda"));
                foreach(string env in Directories(Path.Combine(directory,"envs")))Folder(env,"Conda environment");
            }
        }
        void Walk(string root,int depth,string origin)
        {
            var todo=new Queue<(string Path,int Depth)>();todo.Enqueue((root,0));
            HashSet<string> done=new(Discovery.Paths);
            while(todo.TryDequeue(out var item))
            {
                cancel.ThrowIfCancellationRequested();
                if(done.Count>=12000 || visited.Count>=16000){notes.Add("Scan limit reached. Select a smaller directory to inspect further.");break;}
                if(!done.Add(item.Path) || !SafeDirectory(item.Path))continue;
                Folder(item.Path,origin);
                if(item.Depth>=depth)continue;
                foreach(var directory in Directories(item.Path,1024))
                {
                    if(todo.Count>16000){notes.Add("Directory queue capped. Select a smaller folder.");break;}
                    if(Path.GetFileName(directory).ToLowerInvariant() is ".git" or ".svn" or ".hg" or "node_modules" or
                       "cache" or "logs" or ".gradle" or ".nuget" or "incremental" or "sessions" or "target" or "$recycle.bin")continue;
                    todo.Enqueue((directory,item.Depth+1));
                }
            }
        }

        void CollectManaged(InstallIndex index)
        {
            foreach(var receipt in index.Versions)
            {
                string? id=receipt.Id switch
                {
                    ToolId.Acp=>"codex-acp",ToolId.GitHub=>"gh",ToolId.Rust=>"rustc",ToolId.Java=>"java",
                    ToolId.BuildTools=>"msbuild",ToolId.Llvm=>"clang",ToolId.Sqlite=>"sqlite",
                    ToolId.Cog=>null,_=>receipt.Id.ToString().ToLowerInvariant()
                };
                if(id==null)continue;
                bool active=index.Active.GetValueOrDefault(receipt.Id)==receipt.Key;
                string packageRoot=receipt.Id is ToolId.Java or ToolId.Go or ToolId.Flutter or ToolId.Kotlin or ToolId.Gradle?
                    Path.GetDirectoryName(Path.GetDirectoryName(receipt.FullName)!)!:
                    receipt.Id==ToolId.Node?Path.GetDirectoryName(receipt.FullName)!:receipt.Directory;
                Add(new(id,receipt.FullName,"Installation Center",receipt.Version,receipt.Fingerprint,packageRoot,
                    active?"Selected":"Side by side",Ownership.CogManaged,active,receipt.Package));
                foreach(var companion in receipt.Companions)
                {
                    string path=InstallFiles.Child(receipt.Directory,companion.Key);
                    foreach(string alias in Ids(path))
                    {
                        var product=DevelopmentCatalog.Get(alias).Product;
                        Add(new(alias,path,"Installation Center",Hash:companion.Value,Root:packageRoot,
                            Owner:Ownership.CogManaged,Chosen:active && product!=null &&
                                (Discovery.Paths.Equals(index.Executable(product.Value),path) ||
                                 receipt.Id==product && alias is "pip" or "javac" or "jar" ||
                                 receipt.Id==ToolId.Rust && alias is "cargo" or "clippy" or "rustfmt" or "rustdoc" or "cargo-fmt"),Package:receipt.Package));
                    }
                }
                if(receipt.Id==ToolId.Acp && receipt.BundledCodex is {Length:>0} version)
                {
                    string path=Path.Combine(receipt.Directory,"node_modules","@openai","codex","bin","codex.js");
                    if(SafeFile(path))Add(new("codex",path,"ACP dependency",version,Root:receipt.Directory,
                        Variant:"ACP dependency",Owner:Ownership.CogManaged));
                }
                if(receipt.Id is ToolId.Node or ToolId.Npm or ToolId.Flutter)
                    Folder(Path.GetDirectoryName(receipt.FullName)!,"Installation Center",Ownership.CogManaged);
            }
            foreach(string path in index.External.Values)Files(path,"Selected in Installation Center",Ownership.UserManaged);
        }
        void ReadEnvironment()
        {
            foreach(var scope in new[]{EnvironmentVariableTarget.Process,EnvironmentVariableTarget.User,EnvironmentVariableTarget.Machine})
            {
                foreach(string folder in EnvironmentPaths(scope))
                {
                    if(scope==EnvironmentVariableTarget.Process)pathOrder.TryAdd(Path.GetFullPath(folder),pathOrder.Count);
                    Folder(folder,scope+" PATH");
                }
                foreach(string key in new[]{"JAVA_HOME","JDK_HOME","ANDROID_HOME","ANDROID_SDK_ROOT","ANDROID_NDK_HOME",
                    "CARGO_HOME","RUSTUP_HOME","DOTNET_ROOT","CUDA_PATH","CONDA_PREFIX","VIRTUAL_ENV","GRADLE_HOME",
                    "GOPATH","GOROOT","FLUTTER_ROOT","DART_SDK","LLVM_HOME","MAVEN_HOME","NPM_CONFIG_PREFIX","KOTLIN_HOME"})
                {
                    if(Environment.GetEnvironmentVariable(key,scope) is not {Length:>0} value)continue;
                    string path=Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
                    if(!SafeDirectory(path)){notes.Add($"{scope} {key} has no accessible local directory.");continue;}
                    if(key is "ANDROID_HOME" or "ANDROID_SDK_ROOT")sdks.Add(path);
                    if(key=="CARGO_HOME")cargoRoots.Add(path);
                    if(key=="RUSTUP_HOME")rustRoots.Add(path);
                    Root(path,scope+" "+key);
                }
            }
        }
        async Task Standard()
        {
            var packages=Discovery.Packages(cancel);
            try
            {
                foreach(var hint in Registry(request.CodexHome))
                {
                    switch(hint.Id)
                    {
                        case "@androidHome":sdks.Add(hint.Path);break;
                        case "@cargoHome":cargoRoots.Add(hint.Path);break;
                        case "@rustupHome":rustRoots.Add(hint.Path);break;
                        case "@vsRoot":vsRoots.Add(hint.Path);break;
                        case "@flutterRoot":flutterRoots.Add(hint.Path);break;
                        default:if(hint.Id.StartsWith('@'))Root(hint.Path,hint.Origin);else Add(hint);break;
                    }
                }
            }
            catch(Exception e) when(e is not OperationCanceledException){notes.Add("The optional universal registry was unreadable. A local scan continued.");}
            try{if(AndroidInventory.FromRegistry(request.CodexHome) is {} android && LocalPath(android))sdks.Add(android);}
            catch{notes.Add("The optional Android registry could not be read.");}
            Applications(Root,Add);
            try
            {
                foreach(var instance in await VisualStudioPackages.Instances(cancel))
                    if(SafeDirectory(instance.Root))vsRoots.Add(instance.Root);
            }
            catch(OperationCanceledException){throw;}
            catch{notes.Add("Visual Studio's registered instances could not be enumerated. Other discovery sources were retained.");}
            foreach(string path in Discovery.Browsers())Files(path,"Browser registration");
            foreach(var command in Discovery.QuickCandidates("",request.CodexHome))
                if(SafeFile(command.Path))Add(new("codex",command.Path,command.Source,Package:command.Channel.ToString()));
            foreach(var folder in new[]{Path.Combine(User,".cargo"),Path.Combine(User,".dotnet"),Path.Combine(User,"miniconda3"),
               Path.Combine(User,"anaconda3"),Path.Combine(User,".bun"),Path.Combine(User,".deno"),Path.Combine(Local,"Programs","Ollama"),
               Path.Combine(Local,"Microsoft","WinGet","Links"),Path.Combine(Local,"Android","Sdk"),Path.Combine(User,"flutter"),
               Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"npm"),
               Path.Combine(Environment.SystemDirectory,"OpenSSH"),Path.Combine(Environment.SystemDirectory,"inetsrv"),
               Path.GetPathRoot(Environment.SystemDirectory)+@"msys64\usr",Path.GetPathRoot(Environment.SystemDirectory)+@"msys64\mingw64",
               Path.GetPathRoot(Environment.SystemDirectory)+@"msys64\ucrt64",Path.GetPathRoot(Environment.SystemDirectory)+@"xampp"})
                Root(folder,"Installation directory");
            if(SafeDirectory(Path.Combine(User,".rustup")))rustRoots.Add(Path.Combine(User,".rustup"));
            foreach(string programs in new[]{Programs,ProgramX86,Path.Combine(Local,"Programs")}.Distinct(Discovery.Paths))
            {
                foreach(string group in new[]{@"Android\Android Studio","CMake","Git","GitHub CLI","dotnet","Go","nodejs","LLVM","IIS Express",
                    @"NVIDIA Corporation\NVSMI",@"Microsoft Visual Studio\Installer",@"Docker\Docker\resources","OpenSSL-Win64","Apache24","PHP"})
                    Root(Path.Combine(programs,group),"Installed location");
                foreach(string group in new[]{"Python","PowerShell","Java","Microsoft","Eclipse Adoptium","Amazon Corretto","Zulu","JetBrains",
                    "PostgreSQL","MySQL","R",@"NVIDIA GPU Computing Toolkit\CUDA",@"NVIDIA\CUDNN",@"Microsoft SQL Server\Client SDK\ODBC"})
                    foreach(var folder in Directories(Path.Combine(programs,group)))
                    {
                        if(group=="Microsoft" && !Path.GetFileName(folder).StartsWith("jdk",StringComparison.OrdinalIgnoreCase))continue;
                        Root(folder,"Installed location");
                        if(group=="Microsoft SQL Server\\Client SDK\\ODBC")Folder(Path.Combine(folder,"Tools","Binn"),"SQL client");
                    }
                foreach(var year in Directories(Path.Combine(programs,"Microsoft Visual Studio")))
                    foreach(var edition in Directories(year))
                        if(SafeFile(Path.Combine(edition,"Common7","Tools","VsDevCmd.bat")))vsRoots.Add(edition);
            }
            foreach(string row in await packages)
            {
                var parts=row.Split('|');
                if(parts.Length!=3 || !SafeDirectory(parts[2]))continue;
                if(parts[0]=="Microsoft.PowerShell")Add(new("powershell",Path.Combine(parts[2],"pwsh.exe"),
                    "Microsoft Store package",parts[1],Root:parts[2],Owner:Ownership.PackageManager));
                if(parts[0]=="OpenAI.CodexCLI")Folder(parts[2],"Microsoft Store package",Ownership.PackageManager);
            }
            if(request.Mode==ScanMode.Advanced)
            {
                foreach(string folder in new[]{Path.Combine(Local,"Microsoft","WinGet","Packages"),Path.Combine(User,"scoop","apps"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"chocolatey","lib"),
                    Path.Combine(Local,"JetBrains","Toolbox","apps"),Path.Combine(Programs,"NVIDIA Corporation"),
                    Path.Combine(Programs,"Microsoft SQL Server"),Path.Combine(User,".jdks"),Path.Combine(User,".local","bin")})
                    Walk(folder,Math.Clamp(request.Depth,2,7),"Advanced scan");
            }
        }
        void Project()
        {
            foreach(string sub in new[]{"",".venv","venv",".venv\\Scripts","venv\\Scripts","android","node_modules\\.bin",".devcontainer","tools\\bin"})
                Folder(Path.Combine(request.Project,sub),"Project folder",Ownership.Project);
            foreach(string file in new[]{"local.properties",@"android\local.properties"})
            {
                string path=Path.Combine(request.Project,file);
                if(!SafeFile(path,65536))continue;
                foreach(string line in File.ReadLines(path))
                {
                    if(!line.StartsWith("sdk.dir=") && !line.StartsWith("flutter.sdk="))continue;
                    string folder=line[(line.IndexOf('=')+1)..].Trim().Replace(@"\\",@"\").Replace(@"\:",":");
                    if(!SafeDirectory(folder))continue;
                    if(line.StartsWith("sdk."))sdks.Add(folder);else flutterRoots.Add(folder);
                }
            }
        }
    }
    public static void InvalidateDependents(DevelopmentTool[] records)
    {
        var index=records.ToDictionary(record=>record.Key);
        for(int i=0;i<records.Length;i++)
        {
            var item=records[i];
            if(!item.VerifiedInputs.Any(pair=>!index.TryGetValue(pair.Key,out var value) ||
                !value.ActiveAllowed || !Discovery.Paths.Equals(value.Fingerprint,pair.Value)))continue;
            records[i]=item with { Condition=ToolCondition.Untested,Level=VerificationLevel.Identification,LastTest="",
                VerifiedInputs=[],Capabilities=[],LastSuccess=null,LastExitCode=null,Architectures=[],
                Limitation="A dependency changed or disappeared. Repeat the functional test before relying on its results." };
        }
    }
    public static DevelopmentTool[] Rank(IEnumerable<DevelopmentTool> found,IReadOnlyDictionary<string,int> paths)
    {
        int Position(DevelopmentTool t)=>paths.TryGetValue(Path.GetDirectoryName(t.Path)??"",out int number)?number:int.MaxValue;
        var list=new List<DevelopmentTool>();
        foreach(var group in found.GroupBy(t=>t.Id))
        {
            var items=group.OrderBy(Position).ThenBy(t=>t.Path,Discovery.Paths).ToArray();
            var first=new Dictionary<string,int>(Discovery.Paths);
            foreach(var tool in items)
            {
                bool onPath=Position(tool)!=int.MaxValue && tool.Available && tool.Definition.Activation!=ActivationKind.Metadata;
                string name=Path.GetFileNameWithoutExtension(tool.Path);
                bool shadow=onPath && first.TryGetValue(name,out var pos) && pos<Position(tool);
                if(onPath)first.TryAdd(name,Position(tool));
                list.Add(tool with {OnPath=onPath,Shadowed=shadow,Alternatives=items.Where(t=>t.Key!=tool.Key).Take(100).Select(t=>t.Key).ToArray()});
            }
        }
        return [..list.OrderBy(t=>t.Category).ThenBy(t=>t.Name).ThenByDescending(t=>t.Preferred)
            .ThenByDescending(t=>t.ActiveAllowed).ThenBy(t=>t.Shadowed).ThenByDescending(t=>t.Version)];
    }
    public static string? FindVsRoot(string file)
    {
        if(!LocalPath(file))return null;
        for(var dir=new DirectoryInfo(Path.GetDirectoryName(file)!);dir!=null;dir=dir.Parent)
            if(dir.Name is "VC" or "Common7" or "MSBuild" && dir.Parent is {} parent &&
                SafeFile(Path.Combine(parent.FullName,"Common7","Tools","VsDevCmd.bat")))return parent.FullName;
        return null;
    }
}
