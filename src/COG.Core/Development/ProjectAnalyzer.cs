using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Cog.DevelopmentSources;

namespace Cog;

public sealed record ProjectReadiness(string Root,string[] Ecosystems,string[] Markers,ToolRequirement[] Requirements,
    string[] Notes,string[] Architectures,string SdkRoot,string JavaRoot)
{
    public Resolution[] Resolve(DevelopmentState state)
    {
        var filtered=new DevelopmentState {Instruments=state.Instruments.Where(r=>
            (JavaRoot=="" || r.Id is not ("java" or "javac" or "jar") || Discovery.Paths.Equals(JavaRoot,r.Root)) &&
            (SdkRoot=="" || r.Category!="Android" || r.Sdk=="" || Discovery.Paths.Equals(SdkRoot,r.Sdk))).ToList()};
        return DevelopmentResolver.Resolve(filtered,Requirements,DevelopmentResolver.Saved(state,Root));
    }
    public string Summary(DevelopmentState state)
    {
        var results=Resolve(state);
        var text=new StringBuilder(Ecosystems.Length==0?"No supported project markers found.":string.Join(" • ",Ecosystems));
        text.AppendLine().AppendLine("Static review only. No project code has run.");
        if(Architectures.Length!=0)text.AppendLine("Targets    "+string.Join(" • ",Architectures));
        if(SdkRoot!="")text.AppendLine("Android SDK    "+SdkRoot);
        if(JavaRoot!="")text.AppendLine("Project JDK    "+JavaRoot);
        foreach(var result in results)
        {
            text.AppendLine().AppendLine(result.Label);
            if(result.Requirement.Detail!="")text.AppendLine("  "+result.Requirement.Detail);
            if(!result.Satisfied || result.Tool?.Limitation!="")text.AppendLine("  "+result.Decision);
            else if(result.Tool!=null)text.AppendLine("  "+result.Tool.Path);
        }
        foreach(string note in Notes)text.AppendLine().AppendLine(note);
        return text.ToString().Trim();
    }
}

public static class ProjectAnalyzer
{
    static readonly string[] Markers=["pyproject.toml","requirements.txt","environment.yml","environment.yaml","Pipfile",
        "poetry.lock","uv.lock","package.json","package-lock.json","pnpm-lock.yaml","yarn.lock","Cargo.toml",
        "rust-toolchain.toml","rust-toolchain","CMakeLists.txt","CMakePresets.json","build.gradle","build.gradle.kts",
        "gradle-wrapper.properties","settings.gradle","settings.gradle.kts","gradle.properties","local.properties",
        "pubspec.yaml","pom.xml","global.json","Directory.Build.props","go.mod","Dockerfile","devcontainer.json",
        ".nvmrc",".node-version",".python-version",".java-version","gradlew.bat","Gemfile","Project.toml"];
    static readonly JsonDocumentOptions Options=new(){MaxDepth=32,AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip};
    static string Value(string text,string pattern)=>Regex.Match(text,pattern,
        RegexOptions.IgnoreCase|RegexOptions.Multiline|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(120)).Groups[1].Value;
    static string Numeric(string text)=>Value(text,@"^\s*([<>~^= ]*\d{1,5}(?:\.\d{1,10}){0,3}(?:\s*(?:,|\|\|)?\s*[><=]+\s*\d+(?:\.\d+){0,3})*)")
        .Trim().Replace(","," ").Replace("==","=");
    static string Field(JsonElement root,string key)=>root.ValueKind==JsonValueKind.Object && root.TryGetProperty(key,out var v)
        && v.ValueKind==JsonValueKind.String?v.GetString()!:"";
    static string SdkRange(string actual,string policy)
    {
        if(!Version.TryParse(actual,out var v) || v.Build<0)return "";
        return policy switch
        {
            "disable"=>actual,
            "feature" or "latestFeature"=>$">={actual} <{v.Major}.{v.Minor+1}.0",
            "minor" or "latestMinor"=>$">={actual} <{v.Major+1}.0.0",
            "major" or "latestMajor"=>">="+actual,
            _=>$">={actual} <{v.Major}.{v.Minor}.{v.Build/100*100+100}"
        };
    }
    public static ProjectReadiness Analyze(string folder,CancellationToken cancel=default)
    {
        if(!SafeDirectory(folder))throw new InvalidDataException("Choose a local, readable project folder without directory links.");
        var root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var notes=new List<string>();
        var families=new HashSet<string>();
        var markers=new List<string>();
        var tools=new List<ToolRequirement>();
        var targets=new HashSet<string>();
        string sdkRoot="",javaRoot="";
        bool wrapper=SafeFile(Path.Combine(root,"gradlew.bat")) || SafeFile(Path.Combine(root,"android","gradlew.bat"));
        int files=0;
        var roots=new[]{root,Path.Combine(root,"android"),Path.Combine(root,"app"),Path.Combine(root,"android","app"),
            Path.Combine(root,"gradle","wrapper"),Path.Combine(root,"android","gradle","wrapper"),
            Path.Combine(root,".devcontainer"),Path.Combine(root,"windows"),Path.Combine(root,"src")}.ToList();
        roots.AddRange(Directories(Path.Combine(root,"src"),24));
        foreach(string dir in roots.Distinct(Discovery.Paths))
        {
            cancel.ThrowIfCancellationRequested();
            if(!SafeDirectory(dir))continue;
            string[] paths;
            try
            {
                paths=Directory.EnumerateFiles(dir,"*",new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true})
                    .Take(8000).Where(p=>Markers.Contains(Path.GetFileName(p),Discovery.Paths) ||
                        Path.GetExtension(p).ToLowerInvariant() is ".csproj" or ".fsproj" or ".vbproj" or ".vcxproj" or ".sln" or ".slnx")
                    .Order(Discovery.Paths).Take(100).ToArray();
            }
            catch{notes.Add("An inaccessible project folder was skipped.");continue;}
            foreach(string path in paths)
            {
                if(++files>160)break;
                cancel.ThrowIfCancellationRequested();
                string file=Path.GetFileName(path).ToLowerInvariant();
                string marker=Path.GetRelativePath(root,path);
                markers.Add(marker);
                void Need(string id,string version="",bool optional=false,string detail="",string variant="")=>
                    tools.Add(new(id,version,optional,marker+(detail==""?"":" • "+detail),variant));
                try
                {
                    if(!SafeFile(path,1_048_576))
                    {
                        notes.Add("A large or inaccessible marker was skipped. Review "+marker+".");continue;
                    }
                    // No shell, build evaluation, dependency fetch, MSBuild imports or Gradle execution.
                    string s=File.ReadAllText(path);
                    switch(file)
                    {
                        case "pyproject.toml":
                        case "requirements.txt":
                        case "environment.yml":
                        case "environment.yaml":
                        case "pipfile":
                        case ".python-version":
                            families.Add("Python");
                            bool conda=file.StartsWith("environment.");
                            string py=file==".python-version"?s:Value(s,@"(?:requires-python\s*=\s*[""']|^\s*-\s*python\s*=?\s*|python_version\s*=\s*[""'])([><=~^.,\d ]+)");
                            Need("python",Numeric(py),variant:conda?"Conda":"");
                            if(conda)Need("conda");else Need("pip",optional:file!="requirements.txt");
                            if(s.Contains("[tool.poetry]"))Need("poetry");
                            break;
                        case "poetry.lock":Need("poetry");break;
                        case "uv.lock":Need("uv");break;
                        case "package.json":
                            families.Add("JavaScript / TypeScript");
                            using(var doc=JsonDocument.Parse(s,Options))
                            {
                                var json=doc.RootElement;
                                string engine=json.TryGetProperty("engines",out var engines)?Field(engines,"node"):"";
                                Need("node",Numeric(engine));
                                string manager=Field(json,"packageManager").Split('@').First();
                                if(manager is "npm" or "yarn" or "pnpm" or "bun")Need(manager,Numeric(Field(json,"packageManager").Split('@').ElementAtOrDefault(1)??""));
                                else Need("npm",optional:true);
                                if(json.TryGetProperty("devDependencies",out var libs) && Field(libs,"typescript")!="")
                                    Need("typescript",Numeric(Field(libs,"typescript")),true,"A project-local installation may satisfy this requirement.");
                            }
                            break;
                        case "package-lock.json":Need("npm");break;
                        case "yarn.lock":Need("yarn");break;
                        case "pnpm-lock.yaml":Need("pnpm");break;
                        case ".nvmrc":
                        case ".node-version":Need("node",Numeric(s.TrimStart('v')));break;
                        case "cargo.toml":
                            families.Add("Rust");Need("cargo");
                            string min=Value(s,@"^\s*rust-version\s*=\s*[""']([\d.]+)");
                            Need("rustc",min!=""?">="+min:"");break;
                        case "rust-toolchain":
                        case "rust-toolchain.toml":
                            families.Add("Rust");Need("rustup");
                            string channel=file=="rust-toolchain"?s.Trim():Value(s,@"^\s*channel\s*=\s*[""']([\w.\-]+)");
                            Need("rustc",Numeric(channel));
                            if(channel is "nightly" or "beta" or "stable" || channel.StartsWith("nightly-"))
                                notes.Add("Respect the pinned Rust channel. Toolchain auto-install is disabled for probes.");
                            foreach(string comp in new[]{"rustfmt","clippy"})if(s.Contains("\""+comp+"\""))Need(comp);
                            foreach(Match m in Regex.Matches(s,@"""([a-z0-9_]+-[a-z]+-[a-z0-9_-]+)""",RegexOptions.None,TimeSpan.FromMilliseconds(100)))
                                targets.Add(m.Groups[1].Value);
                            break;
                        case "cmakelists.txt":
                        case "cmakepresets.json":
                            families.Add("C / C++");
                            string ver=Value(s,@"cmake_minimum_required\s*\(\s*VERSION\s+([\d.]+)");
                            Need("cmake",ver==""?"":">="+ver);
                            if(s.Contains("Ninja"))Need("ninja");
                            if(s.Contains("CUDA"))Need("nvcc");
                            if(s.Contains("MSVC"))Need("cl",optional:true);
                            break;
                        case "build.gradle":
                        case "build.gradle.kts":
                        case "settings.gradle":
                        case "settings.gradle.kts":
                            families.Add("JVM / Gradle");
                            Need(wrapper?"gradle-wrapper":"gradle");
                            var java=Value(s,@"(?:JavaVersion\.VERSION_|JavaLanguageVersion\.of\(|jvmToolchain\(|jvmTarget\s*=\s*[""'])(\d+)");
                            Need("java",java);
                            if(s.Contains("com.android.") || s.Contains("compileSdk") || s.Contains("ndkVersion"))
                            {
                                families.Add("Android");Need("android-sdk");
                                string api=Value(s,@"compileSdk(?:Version)?\s*=?\s*[""']?(?:android-)?([\d.]+)");
                                if(api!="")Need("platform",api);
                                string ndk=Value(s,@"ndkVersion\s*=?\s*[""']([\d.]+)");
                                if(ndk!="")Need("ndk",ndk);
                                else if(s.Contains("ndkVersion"))notes.Add("The Android NDK version depends on a build variable. No version was assumed.");
                                string cmake=Value(s,@"cmake\s*\{[^{}]{0,800}?\bversion\s*=?\s*[""']([\d.]+)");
                                if(cmake!="")Need("android-cmake",cmake);
                                string build=Value(s,@"buildToolsVersion\s*=?\s*[""']([\d.]+)");
                                Need("build-tools",build);
                                foreach(string abi in new[]{"x86","x86_64","armeabi-v7a","arm64-v8a","riscv64"})
                                    if(s.Contains("\""+abi+"\"")||s.Contains("'"+abi+"'"))targets.Add(abi);
                            }
                            break;
                        case "gradlew.bat":Need("gradle-wrapper",detail:"Project script. Review before running.");break;
                        case "gradle-wrapper.properties":
                            string pinned=Value(s,@"gradle-([\d.]+)-(?:bin|all)\.zip");
                            if(pinned!="")notes.Add($"The project wrapper pins Gradle {pinned}. It may need a download on first use.");
                            Need("gradle-wrapper");break;
                        case "local.properties":
                        case "gradle.properties":
                            foreach(var line in s.Split('\n'))
                            {
                                if(!line.StartsWith("sdk.dir=") && !line.StartsWith("org.gradle.java.home="))continue;
                                string location=line[(line.IndexOf('=')+1)..].Trim().Replace(@"\\",@"\").Replace(@"\:",":");
                                if(!LocalPath(location)){notes.Add("Review the project-specific SDK or JDK location.");continue;}
                                if(line.StartsWith("sdk.")){sdkRoot=location;Need("android-sdk");}
                                else {javaRoot=location;Need("java");}
                                if(!SafeDirectory(location))notes.Add("The configured project toolchain directory is unavailable.");
                            }
                            break;

                        case "pubspec.yaml":
                            bool flutter=Regex.IsMatch(s,@"(?m)^\s*flutter\s*:")||s.Contains("sdk: flutter");
                            families.Add(flutter?"Flutter":"Dart");
                            Need("dart",Numeric(Value(s,@"^\s*sdk:\s*[""']?([><=^~0-9. ]+)")));
                            if(flutter)Need("flutter");break;
                        case "pom.xml":
                            families.Add("Java / Maven");Need("maven");
                            Need("java",Value(s,@"<(?:maven\.compiler\.release|java.version)>(\d+)"));break;
                        case ".java-version":Need("java",Numeric(s));break;
                        case "global.json":
                            families.Add(".NET");Need("dotnet");
                            using(var doc=JsonDocument.Parse(s,Options))
                            {
                                if(doc.RootElement.TryGetProperty("sdk",out var sdk))
                                {
                                    string version=Field(sdk,"version"),policy=Field(sdk,"rollForward");
                                    Need("dotnet-sdk",SdkRange(version,policy),detail:"SDK selection and roll-forward policy");
                                }
                            }
                            break;
                        case "go.mod":
                            families.Add("Go");string go=Value(s,@"^go\s+([\d.]+)");
                            Need("go",go==""?"":">="+go);break;
                        case "dockerfile":
                        case "devcontainer.json":
                            families.Add("Containers");Need("docker",optional:true,detail:"An alternate container engine may also work.");break;
                        case "gemfile":families.Add("Ruby");Need("ruby");break;
                        case "project.toml":families.Add("Julia");Need("julia",optional:true);break;
                        default:
                            if(file.EndsWith(".vcxproj")){families.Add("Windows C++");Need("cl");Need("msbuild");Need("windows-sdk");}
                            else if(file.EndsWith(".sln") || file.EndsWith(".slnx"))
                            {families.Add("Visual Studio solution");Need("msbuild",optional:true);}
                            else
                            {
                                families.Add(".NET");Need("dotnet");Need("dotnet-sdk");
                                string version=Value(s,@"<TargetFrameworks?>\s*net(\d+)\.\d+");
                                if(version!="")notes.Add("The target framework includes .NET "+version+". Check the reference packs separately.");
                            }
                            foreach(Match m in Regex.Matches(s,@"\b(?:win|linux|osx|android)-(x64|x86|arm64|arm)\b"))
                                targets.Add(m.Value);
                            break;
                    }
                }
                catch(Exception e) when(e is IOException or ArgumentException or JsonException or UnauthorizedAccessException or
                    InvalidOperationException or RegexMatchTimeoutException)
                {
                    notes.Add("Could not interpret "+marker+". Review the file before resolving this project.");
                }
            }
        }
        var result=new List<ToolRequirement>();
        foreach(var group in tools.GroupBy(t=>t.Id))
        {
            var versions=group.Where(t=>t.Version!="").Select(r=>r.Version).Distinct().ToArray();
            if(versions.Length>1 && !versions.Any(v=>versions.All(c=>DevelopmentRegistry.VersionMatches(v,c))))
                notes.Add("Potential version conflict for "+DevelopmentCatalog.Get(group.Key).Name+". Review the individual requirements.");
            var exact=group.Where(t=>t.Variant!="").FirstOrDefault()?.Variant??"";
            foreach(string version in versions.Length==0?[""]:versions)
            {
                var best=group.First(r=>r.Version==version);
                result.Add(best with {Optional=group.All(r=>r.Optional),Variant=exact});
            }
        }
        return new(root,[..families],[..markers],[..result],[..notes.Distinct()],[..targets],sdkRoot,javaRoot);
    }
}
