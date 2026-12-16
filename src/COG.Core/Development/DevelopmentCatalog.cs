namespace Cog;

// Compiled providers describe known names and diagnostic arguments. External
// inventories supply location hints only. No scripts or plugins are loaded from them.
public static class DevelopmentCatalog
{
    static readonly IInstrumentProvider[] Providers=[new LanguageProvider(),new MobileProvider(),new SystemsProvider(),new LocalWebProvider()];
    public static readonly IReadOnlyDictionary<string,InstrumentDefinition> Items=Providers.SelectMany(p=>p.Definitions())
        .ToDictionary(item=>item.Id,StringComparer.Ordinal);
    public static InstrumentDefinition Get(string id)=>Items.TryGetValue(id,out var spec)?spec:throw new InvalidDataException("Unknown tool identifier.");
    public static IEnumerable<CapabilityReport> Capabilities()=>Items.Values.Select(s=>new CapabilityReport(
        s.Id,s.Name,s.Category,s.CanProbe?"Diagnostic command":"File or metadata",s.Test==Workload.None?"No workload":s.Test.ToString(),
        s.Installation,s.Repair,s.Targets,s.Docs));
}
abstract class ProviderBase:IInstrumentProvider
{
    public abstract IEnumerable<InstrumentDefinition> Definitions();
    protected static InstrumentDefinition Define(string id,string label,string category,string vendor,string names,string docs,
        ToolId? package=null,Workload test=Workload.None,string diagnostic="",ActivationKind activation=ActivationKind.Directory,
        string needs="",string targets="Windows")=>
        new(id,label,category,vendor,Parts(names),"https://"+docs,package,test,Parts(diagnostic),activation,Parts(needs),Parts(targets));
    static string[] Parts(string value)=>value.Split('|',StringSplitOptions.RemoveEmptyEntries);
}

sealed class LanguageProvider:ProviderBase
{
    public override IEnumerable<InstrumentDefinition> Definitions()
    {
        const string py="Python",jvm="Java & JVM",rust="Rust",web="JavaScript & web",more="Languages & science";
        const string rustDocs="rust-lang.github.io/rustup/",javaDocs="dev.java/learn/",pyDocs="docs.python.org/3/";
        yield return Define("python","Python interpreter",py,"Python","python.exe|python3.exe",pyDocs,ToolId.Python,Workload.Python,"-I|--version",ActivationKind.Python);
        yield return Define("py","Python launcher",py,"Python","py.exe",pyDocs+"using/windows.html",diagnostic:"--list");
        yield return Define("pip","pip",py,"PyPA","pip.exe|pip3.exe","pip.pypa.io/en/stable/",ToolId.Python,diagnostic:"--version",needs:"python");
        yield return Define("conda","Conda",py,"Anaconda","conda.exe|conda.bat","docs.conda.io/",diagnostic:"--version",activation:ActivationKind.Conda);
        yield return Define("anaconda","Anaconda",py,"Anaconda","anaconda.exe","www.anaconda.com/docs/",activation:ActivationKind.Conda);
        yield return Define("miniconda","Miniconda",py,"Anaconda","","www.anaconda.com/docs/getting-started/miniconda/",activation:ActivationKind.Conda);
        yield return Define("mamba","Mamba / Micromamba",py,"Mamba","mamba.exe|micromamba.exe","mamba.readthedocs.io/",diagnostic:"--version",activation:ActivationKind.Conda);
        yield return Define("venv","Python virtual environment",py,"Python","pyvenv.cfg",pyDocs+"library/venv.html",activation:ActivationKind.Python);
        yield return Define("uv","uv",py,"Astral","uv.exe","docs.astral.sh/uv/",diagnostic:"--version");
        yield return Define("poetry","Poetry",py,"Poetry","poetry.exe","python-poetry.org/docs/",diagnostic:"--version");
        yield return Define("java","Java runtime",jvm,"JVM","java.exe",javaDocs,ToolId.Java,Workload.Java,"-version",ActivationKind.Java);
        yield return Define("javac","Java compiler",jvm,"JDK","javac.exe",javaDocs,ToolId.Java,Workload.Java,"-version",ActivationKind.Java,"java");
        yield return Define("jar","JAR tool",jvm,"JDK","jar.exe",javaDocs,ToolId.Java,diagnostic:"--version",activation:ActivationKind.Java);
        yield return Define("kotlin","Kotlin",jvm,"JetBrains","kotlinc.bat|kotlinc.exe","kotlinlang.org/docs/command-line.html",ToolId.Kotlin,Workload.Kotlin,"-version",needs:"java");
        yield return Define("gradle","Gradle",jvm,"Gradle","gradle.bat","docs.gradle.org/",ToolId.Gradle,Workload.Gradle,"--offline|--version",needs:"java");
        yield return Define("gradle-wrapper","Gradle wrapper",jvm,"Project","gradlew.bat","docs.gradle.org/current/userguide/gradle_wrapper.html",activation:ActivationKind.Wrapper,needs:"java");
        yield return Define("maven","Maven",jvm,"Apache","mvn.cmd|mvn.bat","maven.apache.org/",diagnostic:"--version",needs:"java");
        foreach(var (id,name,file,test,build) in new (string,string,string,Workload,ToolId?)[]
        {
            ("rustup","Rustup","rustup.exe",Workload.None,ToolId.Rust),("rustc","Rust compiler","rustc.exe",Workload.Rust,ToolId.Rust),
            ("cargo","Cargo","cargo.exe",Workload.Cargo,ToolId.Cargo),("rustfmt","Rustfmt","rustfmt.exe",Workload.None,null),
            ("clippy","Clippy","cargo-clippy.exe|clippy-driver.exe",Workload.None,null),("cargo-fmt","Cargo fmt","cargo-fmt.exe",Workload.None,null),
            ("rustdoc","Rustdoc","rustdoc.exe",Workload.None,null)
        })yield return Define(id,name,rust,"Rust",file,rustDocs,build,test,"--version",ActivationKind.Rustup,targets:"Windows|Installed targets");
        yield return Define("rust-target","Rust target library",rust,"Rust","",rustDocs+"cross-compilation.html",activation:ActivationKind.Metadata,targets:"Target dependent");
        yield return Define("node","Node.js",web,"OpenJS","node.exe","nodejs.org/en/docs",ToolId.Node,Workload.Node,"--version");
        yield return Define("npm","npm",web,"npm","npm.cmd|npm.ps1","docs.npmjs.com/",ToolId.Npm,diagnostic:"--version",needs:"node");
        yield return Define("npx","npx",web,"npm","npx.cmd","docs.npmjs.com/cli/commands/npx",ToolId.Npx,diagnostic:"--version",needs:"node");
        yield return Define("yarn","Yarn",web,"Yarn","yarn.cmd|yarn.exe","yarnpkg.com/");
        yield return Define("pnpm","pnpm",web,"pnpm","pnpm.cmd|pnpm.exe","pnpm.io/");
        yield return Define("bun","Bun",web,"Bun","bun.exe","bun.sh/docs",diagnostic:"--version");
        yield return Define("deno","Deno",web,"Deno","deno.exe","docs.deno.com/",diagnostic:"--version");
        yield return Define("typescript","TypeScript",web,"Microsoft","tsc.cmd","www.typescriptlang.org/docs/",diagnostic:"--version",needs:"node");
        yield return Define("browser","Browser developer tools",web,"Browser vendor","chrome.exe|msedge.exe|firefox.exe|brave.exe","developer.mozilla.org/en-US/docs/Learn_web_development/",activation:ActivationKind.Metadata);
        yield return Define("go","Go",more,"Go","go.exe","go.dev/doc/",ToolId.Go,Workload.Go,"version");
        yield return Define("r","R",more,"R Project","R.exe|Rscript.exe","www.r-project.org/",diagnostic:"--version");
        yield return Define("ruby","Ruby",more,"Ruby","ruby.exe","www.ruby-lang.org/en/documentation/",diagnostic:"--version");
        yield return Define("julia","Julia",more,"Julia","julia.exe","docs.julialang.org/",diagnostic:"--version");
        yield return Define("jupyter","Jupyter",more,"Jupyter","jupyter.exe|jupyter-lab.exe","docs.jupyter.org/",diagnostic:"--version");
    }
}
sealed class MobileProvider:ProviderBase
{
    public override IEnumerable<InstrumentDefinition> Definitions()
    {
        const string a="Android",f="Flutter & Dart",docs="developer.android.com/",ndk=docs+"ndk/",tool=docs+"tools/";
        yield return Define("studio","Android Studio",a,"Google","studio64.exe",docs+"studio/",activation:ActivationKind.Metadata,targets:"Android");
        foreach(var (id,name) in new[]{("android-sdk","Android SDK"),("cmdline-tools","Command-line tools"),("build-tools","Build Tools"),
            ("platform-tools","Platform Tools"),("platform","SDK platform"),("system-image","Emulator image"),("avd","Virtual device")})
            yield return Define(id,name,a,"Google","",tool,id=="android-sdk"?ToolId.Android:null,id=="android-sdk"?Workload.AndroidApk:Workload.None,
                activation:id=="android-sdk"?ActivationKind.Android:ActivationKind.Metadata,targets:"Android");
        foreach(var (id,name,file,diagnostic) in new[]{
            ("android","Android CLI","android.exe|android-cli.exe","--no-metrics|--version"),("sdkmanager","SDK Manager","sdkmanager.bat","--version"),
            ("avdmanager","AVD Manager","avdmanager.bat","--help"),("emulator","Android Emulator","emulator.exe","-version"),
            ("adb","ADB","adb.exe","version"),("aapt","AAPT","aapt.exe","version"),("aapt2","AAPT2","aapt2.exe","version"),
            ("apksigner","APK Signer","apksigner.bat","version"),("apkanalyzer","APK Analyzer","apkanalyzer.bat","--help"),
            ("zipalign","Zipalign","zipalign.exe",""),("d8","D8","d8.bat","--version"),("r8","R8","r8.bat|r8.jar",""),
            ("bundletool","Bundletool","bundletool.jar",""),("android-cmake","Android CMake","", "--version"),
            ("android-ninja","Android Ninja","","--version")})
            yield return Define(id,name,a,"Google",file,tool,id is "android" or "sdkmanager" or "adb"?ToolId.Android:null,
                diagnostic:diagnostic,activation:ActivationKind.Android,targets:"Android");
        yield return Define("ndk","Android NDK",a,"Google","",ndk, test:Workload.AndroidNdk,activation:ActivationKind.Ndk,targets:"Android");
        yield return Define("flutter","Flutter SDK",f,"Google","flutter.bat","docs.flutter.dev/",ToolId.Flutter,Workload.Flutter,
            "--no-version-check|--version|--machine",ActivationKind.Flutter,"git","Windows|Android|Web");
        yield return Define("dart","Dart SDK",f,"Google","dart.exe|dart.bat","dart.dev/tools/",ToolId.Dart,Workload.Dart,"--version");
        yield return Define("devtools","Flutter DevTools",f,"Google","","docs.flutter.dev/tools/devtools/",activation:ActivationKind.Metadata);
    }
}

sealed class SystemsProvider:ProviderBase
{
    public override IEnumerable<InstrumentDefinition> Definitions()
    {
        const string ai="AI development",win="Microsoft development",cpp="C & C++",gpu="GPU computing",
            db="Databases",web="Web servers",git="Source control",vm="Virtualization";
        const string ms="learn.microsoft.com/en-us/",vs=ms+"visualstudio/",c=ms+"cpp/",nvidia="docs.nvidia.com/";
        yield return Define("codex","OpenAI Codex CLI",ai,"OpenAI","codex.exe|codex.cmd|codex.ps1","developers.openai.com/codex/",ToolId.Codex,Workload.Codex,"--version");
        yield return Define("codex-acp","Codex ACP",ai,"Agent Client Protocol","codex-acp.exe|codex-acp.cmd|codex-acp.ps1","github.com/agentclientprotocol/codex-acp",ToolId.Acp,Workload.Acp,"--version",needs:"node");
        yield return Define("app-server","Codex App Server",ai,"OpenAI","","github.com/openai/codex/tree/main/codex-rs/app-server",diagnostic:"app-server|--help",needs:"codex");
        yield return Define("mcp","Codex MCP client",ai,"OpenAI","","developers.openai.com/codex/mcp/",diagnostic:"mcp|--help",needs:"codex");
        yield return Define("llama","llama.cpp",ai,"ggml","llama-cli.exe|llama-server.exe","github.com/ggml-org/llama.cpp",diagnostic:"--version");
        yield return Define("ollama","Ollama",ai,"Ollama","ollama.exe","docs.ollama.com/",ToolId.Ollama,diagnostic:"--version");
        yield return Define("onnx","ONNX Runtime",ai,"ONNX","onnxruntime.dll|onnxruntime_providers_cuda.dll|onnxruntime_providers_dml.dll","onnxruntime.ai/docs/",activation:ActivationKind.Metadata);
        yield return Define("torch","PyTorch",ai,"PyTorch","torch_cpu.dll|torch_cuda.dll","pytorch.org/",activation:ActivationKind.Metadata,needs:"python");
        yield return Define("powershell","PowerShell",win,"Microsoft","pwsh.exe|powershell.exe",ms+"powershell/",ToolId.PowerShell,diagnostic:"-NoLogo|-NoProfile|-NonInteractive|-Command|$PSVersionTable.PSVersion.ToString()");
        yield return Define("vs","Visual Studio",win,"Microsoft","devenv.exe",vs,activation:ActivationKind.Metadata);
        yield return Define("buildtools","Visual Studio Build Tools",win,"Microsoft","",vs,ToolId.BuildTools,activation:ActivationKind.Msvc);
        yield return Define("vswhere","Visual Studio Locator",win,"Microsoft","vswhere.exe","github.com/microsoft/vswhere",diagnostic:"-help");
        yield return Define("vsenv","Visual Studio developer environment",win,"Microsoft","VsDevCmd.bat|vcvars64.bat",c+"build/building-on-the-command-line",activation:ActivationKind.Msvc);
        yield return Define("msbuild","MSBuild",win,"Microsoft","MSBuild.exe",vs+"msbuild/",ToolId.BuildTools,diagnostic:"-nologo|-version",activation:ActivationKind.Msvc);
        yield return Define("windows-sdk","Windows SDK",win,"Microsoft","rc.exe",ms+"windows/apps/windows-sdk/",ToolId.BuildTools,activation:ActivationKind.Msvc);
        yield return Define("dotnet",".NET SDK host",win,"Microsoft","dotnet.exe",ms+"dotnet/core/tools/",ToolId.DotNet,Workload.DotNet,"--list-sdks");
        yield return Define("dotnet-sdk",".NET SDK",win,"Microsoft","",ms+"dotnet/core/tools/",ToolId.DotNet,activation:ActivationKind.Metadata);
        yield return Define("dotnet-runtime",".NET runtime",win,"Microsoft","",ms+"dotnet/core/",activation:ActivationKind.Metadata);
        yield return Define("nuget","NuGet",win,"Microsoft","nuget.exe",ms+"nuget/",diagnostic:"help");
        yield return Define("cl","MSVC compiler",cpp,"Microsoft","cl.exe",c,ToolId.BuildTools,Workload.Cpp,"/?",ActivationKind.Msvc);
        foreach(var name in new[]{"link","lib","dumpbin"})
            yield return Define(name,"MSVC "+name,cpp,"Microsoft",name+".exe",c,diagnostic:"/?",activation:ActivationKind.Msvc);
        yield return Define("gcc","GCC",cpp,"GNU","gcc.exe","gcc.gnu.org/",test:Workload.C,diagnostic:"--version");
        yield return Define("g++","G++",cpp,"GNU","g++.exe","gcc.gnu.org/",test:Workload.Cpp,diagnostic:"--version");
        foreach(var name in new[]{"clang","clang++","llvm-ar","llvm-readelf","llvm-strip","llvm-objdump","ld.lld","lld-link","lldb"})
            yield return Define(name,name,cpp,"LLVM",name+".exe","llvm.org/docs/",ToolId.Llvm,
                name=="clang"?Workload.C:name=="clang++"?Workload.Cpp:Workload.None,"--version");
        yield return Define("cmake","CMake",cpp,"Kitware","cmake.exe","cmake.org/documentation/",ToolId.CMake,Workload.CMakeNinja,"--version",needs:"ninja");
        yield return Define("ctest","CTest",cpp,"Kitware","ctest.exe","cmake.org/documentation/",ToolId.CMake,diagnostic:"--version");
        yield return Define("ninja","Ninja",cpp,"Ninja","ninja.exe","ninja-build.org/",ToolId.Ninja,Workload.CMakeNinja,"--version",needs:"cmake");
        yield return Define("make","Make",cpp,"GNU","make.exe|mingw32-make.exe","www.gnu.org/software/make/",diagnostic:"--version");
        yield return Define("mingw","MinGW-w64",cpp,"MinGW","x86_64-w64-mingw32-gcc.exe|i686-w64-mingw32-gcc.exe","www.mingw-w64.org/",test:Workload.C,diagnostic:"--version");
        yield return Define("msys2","MSYS2",cpp,"MSYS2","msys2.exe|msys-2.0.dll","www.msys2.org/",activation:ActivationKind.Metadata);
        yield return Define("gdb","GDB",cpp,"GNU","gdb.exe","www.sourceware.org/gdb/",diagnostic:"--version");
        yield return Define("nvidia-smi","NVIDIA System Management",gpu,"NVIDIA","nvidia-smi.exe",nvidia+"deploy/nvidia-smi/",diagnostic:"--query-gpu=driver_version|--format=csv,noheader");
        yield return Define("nvcc","CUDA toolkit compiler",gpu,"NVIDIA","nvcc.exe",nvidia+"cuda/",test:Workload.Cuda,diagnostic:"--version",activation:ActivationKind.Cuda,needs:"cl|nvidia-smi",targets:"NVIDIA GPU");
        foreach(var (id,name,files) in new[]{("cuda-runtime","CUDA Runtime","cudart64_*.dll"),("cudnn","cuDNN","cudnn64_*.dll"),
            ("tensorrt","TensorRT","nvinfer_*.dll"),("opencl","OpenCL","OpenCL.dll"),("oneapi","Intel oneAPI","icx.exe|sycl*.dll"),
            ("rocm","AMD ROCm","amdhip64*.dll|hipcc.exe")})
            yield return Define(id,name,gpu,id switch {"oneapi"=>"Intel","rocm"=>"AMD","opencl"=>"Khronos",_=>"NVIDIA"},files,
                id switch {"oneapi"=>"www.intel.com/content/www/us/en/docs/oneapi-toolkit/installation-guide-windows/latest/overview.html","rocm"=>"rocm.docs.amd.com/","opencl"=>"www.khronos.org/opencl/",_=>nvidia},
                activation:ActivationKind.Metadata);
        yield return Define("sqlite","SQLite",db,"SQLite","sqlite3.exe","sqlite.org/cli.html",ToolId.Sqlite,Workload.SQLite,"--version");
        yield return Define("psql","PostgreSQL",db,"PostgreSQL","psql.exe|postgres.exe|pg_config.exe","www.postgresql.org/docs/",diagnostic:"--version");
        yield return Define("mysql","MySQL",db,"Oracle","mysql.exe","dev.mysql.com/doc/",diagnostic:"--version");
        yield return Define("mariadb","MariaDB",db,"MariaDB","mariadb.exe","mariadb.com/docs/",diagnostic:"--version");
        yield return Define("sqlserver","SQL Server",db,"Microsoft","sqlservr.exe",ms+"sql/",activation:ActivationKind.Metadata);
        yield return Define("sqlcmd","SQL command-line client",db,"Microsoft","sqlcmd.exe",ms+"sql/tools/sqlcmd/sqlcmd-utility",diagnostic:"-?");
        yield return Define("odbc","ODBC driver",db,"ODBC","","learn.microsoft.com/sql/odbc/",activation:ActivationKind.Metadata);
        yield return Define("db-sdk","Database SDK",db,"Client library","sqlite3.h|libpq-fe.h|mysql.h|sql.h|sqlncli.h",ms+"sql/",activation:ActivationKind.Metadata);
        yield return Define("apache","Apache HTTP Server",web,"Apache","httpd.exe","httpd.apache.org/",diagnostic:"-v");
        yield return Define("php","PHP",web,"PHP","php.exe","www.php.net/",diagnostic:"-n|-v");
        yield return Define("xampp","XAMPP",web,"Apache Friends","xampp-control.exe","www.apachefriends.org/",activation:ActivationKind.Metadata);
        yield return Define("tomcat","Tomcat",web,"Apache","tomcat*.exe|catalina.bat","tomcat.apache.org/",activation:ActivationKind.Metadata);
        yield return Define("iis","IIS",web,"Microsoft","inetmgr.exe|w3wp.exe|iisexpress.exe","www.iis.net/",activation:ActivationKind.Metadata);
        yield return Define("nginx","NGINX",web,"NGINX","nginx.exe","nginx.org/",diagnostic:"-v");
        yield return Define("git","Git",git,"Git","git.exe","git-scm.com/doc",ToolId.Git,Workload.Git,"--version");
        yield return Define("gh","GitHub CLI",git,"GitHub","gh.exe","cli.github.com/manual/",ToolId.GitHub,diagnostic:"--version");
        yield return Define("git-lfs","Git LFS",git,"Git LFS","git-lfs.exe","git-lfs.com/",diagnostic:"version");
        yield return Define("git-credential","Git Credential Manager",git,"Git","git-credential-manager.exe","github.com/git-ecosystem/git-credential-manager",diagnostic:"--version");
        yield return Define("ssh","OpenSSH",git,"OpenSSH","ssh.exe","www.openssh.com/",diagnostic:"-V");
        yield return Define("docker","Docker",vm,"Docker","docker.exe","docs.docker.com/",diagnostic:"--version");
        yield return Define("podman","Podman",vm,"Podman","podman.exe","podman.io/",diagnostic:"--version");
        yield return Define("wsl","Windows Subsystem for Linux",vm,"Microsoft","wsl.exe",ms+"windows/wsl/",diagnostic:"--version");
        yield return Define("hyperv","Hyper-V",vm,"Microsoft","vmms.exe|vmconnect.exe",ms+"virtualization/",activation:ActivationKind.Metadata);
        yield return Define("devcontainer","Development container",vm,"Project","devcontainer.json","containers.dev/",activation:ActivationKind.Metadata);
    }
}
