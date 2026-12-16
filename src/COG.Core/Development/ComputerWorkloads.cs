using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Cog;

public sealed partial class VerificationLab
{
    sealed partial class Trial
    {
        async Task Interpreter(Workload test)
        {
            if(test==Workload.Acp)
            {
                var node=Get("node");
                await Activate(node);
                var index=new InstallStore().Load();
                string? chosen=index.AcpCodex;
                string? reviewed=null;
                if(chosen==null && index.Selected(ToolId.Acp)?.ExternalCodex is {} external)chosen=external;
                if(chosen!=null)
                {
                    var verified=state.Instruments.FirstOrDefault(r=>r.Id=="codex" && r.ActiveAllowed && Discovery.Paths.Equals(r.Path,chosen));
                    if(verified==null)throw new Unavailable("Check the selected external Codex executable before starting ACP.");
                    await DevelopmentIdentity.Recheck(verified,cancel);
                    reviewed=verified.Fingerprint;
                    Remember(verified);
                }
                var watch=Stopwatch.StartNew();
                var result=await AcpProtocol.Test(new(tool.Path,node.Path,chosen),cancel,index:index,approvedCliDigest:reviewed,
                    requiredCodexRange:index.AcpCodex==null?index.Selected(ToolId.Acp)?.CodexRange:null);
                version=result.Version;
                commands.Add(new("ACP initialize",tool.Id,"Negotiated protocol "+result.Protocol,"",0,watch.ElapsedMilliseconds,
                    "Successful protocol handshake",true,"ACP initialize"));
                level=VerificationLevel.Execution;return;
            }
            if(test==Workload.Codex && tool.Architecture=="Script")await Activate(Get("node"));else await Activate();
            switch(test)
            {
                case Workload.Python:
                    const string script="import os,sys; print('COG_OK_42' if 6*7==42 and os.path.samefile(sys.executable,sys.argv[1]) else 'unexpected'); print(sys.version.split()[0])";
                    string output=await Run("Python calculation",tool.Path,["-I","-B","-c",script,tool.Path],Answer,
                        label:"python -I -B -c [interpreter identity and calculation]");
                    version=DevelopmentSources.CleanVersion(output);
                    level=VerificationLevel.Runtime;break;
                case Workload.Node:
                    await Run("Node calculation",tool.Path,["-e","console.log('COG_OK_'+(6*7))"],Answer);
                    level=VerificationLevel.Runtime;break;
                case Workload.SQLite:
                    await Run("SQLite in-memory query",tool.Path,["-batch","-init","NUL",":memory:","SELECT 'COG_OK_' || (6*7);"],Answer);
                    level=VerificationLevel.Execution;break;
                case Workload.Git:
                    await Run("Create disposable repository",tool.Path,["init","--quiet","--template=","--initial-branch=main","."]);
                    await Run("Read repository state",tool.Path,["rev-parse","--is-inside-work-tree"],"true");
                    level=VerificationLevel.Execution;break;
                case Workload.Codex:
                    string cli=await Run("Codex version",tool.Path,["--version"],"codex");
                    version=DevelopmentSources.CleanVersion(cli);
                    if(version=="")throw new TestFailure("The CLI did not report a version.");
                    await Run("Codex command interface",tool.Path,["--help"],"Usage:");
                    level=VerificationLevel.Execution;break;
                default:throw new Unavailable("No local workload is registered.");
            }
        }
        async Task CPrograms()
        {
            if(tool.Variant=="NDK host tool")
                throw new Unavailable("Use the matching Android NDK workload to produce Android shared libraries.");
            bool msvc=tool.Id=="cl";
            if(tool.Id is "clang" or "clang++")await Activate(Get("cl"));else await Activate();
            string[] languages=msvc?["c","cpp"]:tool.Definition.Test==Workload.C?["c"]:["cpp"];
            foreach(string language in languages)
            {
                string source="answer."+language;
                Write(source,language=="c"?"#include <stdio.h>\nint main(void){printf(\"COG_OK_%d\\n\",6*7);return 0;}\n":
                    "#include <iostream>\nint main(){std::cout << \"COG_OK_\" << 6*7 << std::endl;}\n");
                string output="answer-"+language+".exe";
                string[] args=msvc?["/nologo","/W4","/EHsc",source,"/Fe:"+output]:[source,"-o",output];
                await Run("Compile "+(language=="c"?"C":"C++"),tool.Path,args,timeout:80);
                await Native(output,msvc?Path.GetFileName(Path.GetDirectoryName(tool.Path)):Tools.Platform);
            }
        }
        async Task CMakeNinja()
        {
            var cmake=Get("cmake");var ninja=Get("ninja");var cl=Get("cl");
            await Activate(cmake,ninja,cl);
            Write("CMakeLists.txt","cmake_minimum_required(VERSION 3.16)\nproject(cog LANGUAGES CXX)\nadd_executable(check main.cpp)\n");
            Write("main.cpp","#include <cstdio>\nint main(){std::printf(\"COG_OK_%d\\n\",6*7);return 0;}\n");
            await Run("Configure CMake",cmake.Path,["-S",".","-B","build","-G","Ninja","-DCMAKE_CXX_COMPILER="+cl.Path,
                "-DCMAKE_MAKE_PROGRAM="+ninja.Path],timeout:100,label:"cmake -S . -B build -G Ninja [selected compiler and Ninja]");
            await Run("Build with Ninja",ninja.Path,["-C","build","-j","2"],timeout:100);
            await Native(@"build\check.exe",Path.GetFileName(Path.GetDirectoryName(cl.Path)));
        }
        async Task DotNet()
        {
            await Activate();
            var sdks=await Run("List installed SDKs",tool.Path,["--list-sdks"]);
            string sdk=Regex.Matches(sdks,@"(?m)^(\d+\.\d+\.\d+)\s+\[").Select(m=>m.Groups[1].Value)
                .OrderByDescending(Discovery.ParseVersion).FirstOrDefault()??throw new Unavailable("No stable .NET SDK was found with this host.");
            var v=Discovery.ParseVersion(sdk);string framework="net"+v.Major+"."+v.Minor;
            version=sdk;
            Write("global.json","{\"sdk\":{\"version\":\""+sdk+"\",\"rollForward\":\"disable\"}}");
            Write("NuGet.Config","<configuration><packageSources><clear /></packageSources></configuration>");
            Write("check.csproj","<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>"+framework+
                "</TargetFramework><OutputType>Exe</OutputType><UseSharedCompilation>false</UseSharedCompilation>"+
                "<NuGetAudit>false</NuGetAudit></PropertyGroup></Project>");
            Write("Program.cs","System.Console.WriteLine(\"COG_OK_\" + (6*7));");
            variables["NUGET_PACKAGES"]=DirectoryAt("packages");
            variables["MSBUILDDISABLENODEREUSE"]="1";
            await Run("Restore from SDK",tool.Path,["restore","--configfile","NuGet.Config","--disable-build-servers"],timeout:90);
            await Run("Build .NET",tool.Path,["build","-c","Release","--no-restore","--disable-build-servers"],timeout:120);
            await Native(Path.Combine("bin","Release",framework,"check.exe"),tool.Architecture);
        }
        async Task Jvm(Workload test)
        {
            var java=tool.Id=="javac"?Get("java",predicate:r=>Discovery.Paths.Equals(Path.GetDirectoryName(r.Path),Path.GetDirectoryName(tool.Path))):Get("java");
            var javac=Get("javac",predicate:r=>Discovery.Paths.Equals(Path.GetDirectoryName(r.Path),Path.GetDirectoryName(java.Path)));
            await Activate(java,javac);
            if(test==Workload.Java)
            {
                Write("Answer.java","public final class Answer { public static void main(String[] args) { System.out.println(\"COG_OK_\" + (6*7)); } }");
                await Run("Compile Java",javac.Path,["-encoding","UTF-8","Answer.java"]);
                level=VerificationLevel.Compilation;
                await Run("Run Java",java.Path,["-cp",".","Answer"],Answer);
            }
            else if(test==Workload.Kotlin)
            {
                Write("Answer.kt","fun main() { println(\"COG_OK_\" + (6 * 7)) }");
                await Run("Compile Kotlin",tool.Path,["Answer.kt","-include-runtime","-d","answer.jar"],timeout:120);
                level=VerificationLevel.Compilation;
                await Run("Run Kotlin",java.Path,["-jar","answer.jar"],Answer);
            }
            else
            {
                Write("settings.gradle","rootProject.name = 'cog'");
                Write("build.gradle","plugins { id 'application' }\napplication { mainClass = 'Answer' }\n");
                DirectoryAt(@"src\main\java");
                Write(@"src\main\java\Answer.java","class Answer { public static void main(String[] args) { System.out.println(\"COG_OK_\" + (6*7)); } }");
                await Run("Build and run with Gradle",tool.Path,["--offline","--no-daemon","--no-watch-fs","--max-workers=2",
                    "--console=plain","run"],Answer,240);
                Check("Gradle output",File.Exists(FileAt(@"build\classes\java\main\Answer.class")),"Gradle produced a JVM class.");
            }
            targets.Add("JVM");level=VerificationLevel.Runtime;
        }
        async Task Rust(Workload test)
        {
            await Activate(Get("rustc"));
            variables["CARGO_HOME"]=DirectoryAt("cargo-home");
            variables["CARGO_NET_OFFLINE"]="true";
            const string sample="fn main(){println!(\"COG_OK_{}\", 6*7);}";
            if(test==Workload.Cargo)
            {
                Write("Cargo.toml","[package]\nname=\"cog_test\"\nversion=\"0.0.0\"\nedition=\"2021\"\n");
                DirectoryAt("src");Write(@"src\main.rs",sample);
                await Run("Build Cargo project",tool.Path,["build","--offline","-j","2"],timeout:100);
                await Native(@"target\debug\cog_test.exe");
            }
            else
            {
                Write("main.rs",sample);
                await Run("Compile Rust",tool.Path,["main.rs","-o","check.exe"],timeout:80);
                await Native("check.exe");
                if(includeRustAndroid)await RustAndroid();
            }
        }
        async Task Go()
        {
            await Activate();
            Write("main.go","package main\nimport \"fmt\"\nfunc main(){fmt.Printf(\"COG_OK_%d\\n\",6*7)}\n");
            variables["GOCACHE"]=DirectoryAt("go-cache");
            variables["GOPATH"]=DirectoryAt("go-modules");
            variables["GOTELEMETRY"]="off";variables["GOMAXPROCS"]="2";
            await Run("Build Go",tool.Path,["build","-o","check.exe","main.go"],timeout:150);
            await Native("check.exe");
        }
    }
}
