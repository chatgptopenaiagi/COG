using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace Cog;

public sealed partial class VerificationLab
{
    sealed partial class Trial
    {
        async Task Flutter(Workload test)
        {
            if(tool.Path.EndsWith(".bat",StringComparison.OrdinalIgnoreCase))await Activate(Get("git"));else await Activate();
            variables["PUB_CACHE"]=Environment.GetEnvironmentVariable("PUB_CACHE")??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Pub","Cache");
            if(test==Workload.Dart)
            {
                Write("check.dart","void main() { print('COG_OK_'+(6*7).toString()); }\n");
                await Run("Compile Dart",tool.Path,["compile","exe","check.dart","-o","check.exe"],timeout:180);
                await Native("check.exe");return;
            }
            string cache=Path.Combine(Path.GetDirectoryName(tool.Path)!,"cache");
            if(!DevelopmentSources.SafeFile(Path.Combine(cache,"flutter_tools.snapshot")) ||
               !DevelopmentSources.SafeFile(Path.Combine(cache,"artifacts","engine","windows-x64","flutter_tester.exe")))
                throw new Unavailable("The Flutter tooling or Windows test engine is not cached. Initialize Flutter before offline testing.");
            variables["MSBUILDDISABLENODEREUSE"]="1";
            variables["CMAKE_BUILD_PARALLEL_LEVEL"]="2";
            variables["DOTNET_GENERATE_ASPNET_CERTIFICATE"]="false";
            await Run("Create a disposable Flutter project",tool.Path,["--no-version-check","create","--no-pub","--empty","--platforms=windows",
                "--project-name=cog_check","."],timeout:180);
            Write("pubspec.yaml","name: cog_check\npublish_to: none\nenvironment:\n  sdk: '>=3.0.0 <4.0.0'\n"+
                "dependencies:\n  flutter:\n    sdk: flutter\ndev_dependencies:\n  flutter_test:\n    sdk: flutter\n");
            DirectoryAt("test");DirectoryAt("lib");
            Write(@"lib\main.dart","import 'package:flutter/widgets.dart';\n"+
                "const result = Text('COG_OK_42', textDirection: TextDirection.ltr);\nvoid main() => runApp(result);\n");
            Write(@"test\check_test.dart","import 'package:flutter_test/flutter_test.dart';\nimport 'package:cog_check/main.dart';\n"+
                "void main(){testWidgets('answer', (tester) async { await tester.pumpWidget(result); expect(find.text('COG_OK_42'), findsOneWidget); });}\n");
            await Run("Resolve Flutter SDK dependencies offline",tool.Path,["--no-version-check","pub","get","--offline"],timeout:120);
            await Run("Render a Flutter widget",tool.Path,["--no-version-check","test","--no-pub","--reporter","expanded","test/check_test.dart"],
                "All tests passed",240);
            level=VerificationLevel.Runtime;targets.Add("Flutter test engine");
            if(!DevelopmentSources.SafeFile(Path.Combine(cache,"artifacts","engine","windows-x64-release","flutter_windows.dll")) ||
                state.Select("cl") is not {ActiveAllowed:true})
                throw new Unavailable("Widget passed. A cached Windows engine and a verified C++ environment are needed for desktop compilation.");
            await Run("Build Windows desktop sample",tool.Path,["--no-version-check","build","windows","--no-pub","--release"],timeout:480);
            string file=FileAt(@"build\windows\x64\runner\Release\cog_check.exe");
            using var stream=File.OpenRead(file);
            using var input=new PEReader(stream);
            Check("Flutter Windows architecture",input.PEHeaders.CoffHeader.Machine==Machine.Amd64,"The compiled Windows program is x64.");
            targets.Add("Windows x64");level=VerificationLevel.Target;
        }
        async Task Cuda()
        {
            var smi=Get("nvidia-smi");
            await Activate(smi,Get("cl"));
            string info=await Run("Read GPU availability",smi.Path,["--query-gpu=index,compute_cap,memory.free,utilization.gpu",
                "--format=csv,noheader,nounits"]);
            var match=Regex.Match(info,@"(?m)^\s*0,\s*(\d{1,2})\.(\d),\s*(\d+),\s*(\d+)\s*$");
            if(!match.Success || !int.TryParse(match.Groups[3].Value,out int memory) || memory<768 ||
                !int.TryParse(match.Groups[4].Value,out int busy) || busy>=80)
                throw new Unavailable("The first NVIDIA GPU is busy, low on memory, or lacks a readable compute capability. Retry when available.");
            string sm="sm_"+match.Groups[1].Value+match.Groups[2].Value;
            Write("probe.cu","""
                #include <cuda_runtime.h>
                #include <cstdio>
                __global__ void answer(int* value){ *value=6*7; }
                int main(){
                  int *ptr=nullptr, host=0;
                  if (cudaMalloc(&ptr, sizeof(int))!=cudaSuccess) return 1;
                  answer<<<1,1>>>(ptr);
                  if (cudaDeviceSynchronize()!=cudaSuccess) return 2;
                  if (cudaMemcpy(&host,ptr,sizeof(int),cudaMemcpyDeviceToHost)!=cudaSuccess) return 3;
                  cudaFree(ptr);
                  std::printf("COG_OK_%d\n",host);
                  return host==42?0:4;
                }
                """);
            variables["CUDA_CACHE_PATH"]=DirectoryAt("cuda-cache");
            await Run("Compile CUDA "+sm,tool.Path,["-arch="+sm,"--use-local-env","-std=c++17","-o","probe.exe","probe.cu"],timeout:210);
            await Native("probe.exe");targets.Add("NVIDIA "+sm);
        }
    }
}
