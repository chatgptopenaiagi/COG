using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace Cog;

public sealed partial class VerificationLab
{
    sealed partial class Trial
    {
        static readonly Dictionary<string,(int Machine,int Class)> AndroidMachines=new()
        {
            ["armeabi-v7a"]=(40,1),["arm64-v8a"]=(183,2),["x86"]=(3,1),["x86_64"]=(62,2),["riscv64"]=(243,2)
        };
        static string ClangTarget(AndroidAbi abi)=>
            (abi.Name=="armeabi-v7a"?"armv7a-linux-androideabi":abi.Triple.Replace("-none-","-"))+
            Math.Max(24,abi.Api).ToString(System.Globalization.CultureInfo.InvariantCulture);

        async Task CheckElf(string output,DevelopmentTool elf,string abi)
        {
            if(!AndroidMachines.TryGetValue(abi,out var expected))
                throw new Unavailable("This NDK provides an additional target that COG cannot yet validate.");
            byte[] header=new byte[20];
            using(var fs=File.OpenRead(FileAt(output)))fs.ReadExactly(header);
            Check("ELF target "+abi,header.AsSpan(0,4).SequenceEqual(new byte[]{127,69,76,70}) &&
                header[4]==expected.Class && header[5]==1 && BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(16))==3 &&
                BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(18))==expected.Machine,"ELF shared library matches "+abi+".");
            string symbols=await Run("Export table "+abi,elf.Path,["--dyn-syms","--wide",output],"cog_answer");
            Check("Exported function",Regex.IsMatch(symbols,@"(?m)\bFUNC\s+GLOBAL\s+DEFAULT\s+\d+\s+cog_answer\b"),
                "cog_answer is a defined, exported function.");
            targets.Add(abi);
        }
        async Task Ndk()
        {
            var elf=Get("llvm-readelf",predicate:r=>Discovery.Paths.Equals(Path.GetDirectoryName(r.Path),Path.GetDirectoryName(tool.Path)));
            await Activate(elf);
            var variants=AndroidInventory.Abis(tool.Root);
            if(variants.Length==0)throw new Unavailable("This NDK has no readable target metadata.");
            Write("answer.c","#include <stdint.h>\n__attribute__((visibility(\"default\"))) int32_t cog_answer(void){return 6*7;}\n");
            foreach(var abi in variants)
            {
                string output="check-"+abi.Name+".so";
                string target=ClangTarget(abi);
                await Run("Compile Android "+abi.Name,tool.Path,["--target="+target,"-fPIC","-shared","-Wall","-Werror",
                    "-Wl,--no-undefined","answer.c","-o",output],timeout:90);
                level=VerificationLevel.Compilation;
                await CheckElf(output,elf,abi.Name);
            }
            level=VerificationLevel.Target;
        }
        async Task RustAndroid()
        {
            // Only compile for target libraries discovered under this exact compiler.
            // Do not install targets or assume all rustup toolchains share one sysroot.
            string sysroot=(await Run("Read active Rust sysroot",tool.Path,["--print","sysroot"],hideOutput:true)).Trim();
            if(!DevelopmentSources.SafeDirectory(sysroot))throw new Unavailable("The compiler's active sysroot could not be confirmed.");
            var mapping=new Dictionary<string,string>
            {
                ["aarch64-linux-android"]="arm64-v8a",["armv7-linux-androideabi"]="armeabi-v7a",
                ["i686-linux-android"]="x86",["x86_64-linux-android"]="x86_64"
            };
            var installed=state.Instruments.Where(r=>r.Id=="rust-target" && r.Available && mapping.ContainsKey(r.Variant) &&
                Discovery.Paths.Equals(r.Root,sysroot)).DistinctBy(r=>r.Variant).OrderBy(r=>r.Variant,StringComparer.Ordinal).ToArray();
            if(installed.Length==0)throw new Unavailable("Windows passed. No supported Android target libraries were found for this Rust toolchain. Check rustup and rescan.");
            var ndk=Get("ndk");
            var elf=Get("llvm-readelf",predicate:r=>Discovery.Paths.Equals(Path.GetDirectoryName(r.Path),Path.GetDirectoryName(ndk.Path)));
            await Activate(ndk,elf);
            var abis=AndroidInventory.Abis(ndk.Root);
            Write("answer.rs","#[no_mangle]\npub extern \"C\" fn cog_answer() -> i32 {6*7}\n");
            foreach(var item in installed)
            {
                string triple=item.Variant;
                var abi=abis.FirstOrDefault(a=>a.Name==mapping[triple])??
                    throw new Unavailable("The selected NDK lacks target metadata for "+triple+".");
                string lib=(await Run("Resolve Rust library "+triple,tool.Path,["--target",triple,"--print","target-libdir"],hideOutput:true)).Trim();
                if(!Discovery.Paths.Equals(lib,Path.Combine(sysroot,"lib","rustlib",triple,"lib")) ||
                   !Discovery.Paths.Equals(lib,Path.GetDirectoryName(item.Path)) || !DevelopmentSources.SafeFile(item.Path))
                    throw new Unavailable("Rust target files have changed. Scan the selected toolchain again.");
                string output="rust-"+abi.Name+".so";
                string[] args=["--edition=2021","--crate-type=cdylib","-Cpanic=abort","--target",triple,
                    "-Clinker="+ndk.Path,"-Clink-arg=--target="+ClangTarget(abi),"-Clink-arg=-Wl,--no-undefined","answer.rs","-o",output];
                await Run("Compile Rust for "+triple,tool.Path,args,timeout:100,
                    label:"rustc "+string.Join(" ",args).Replace(ndk.Path,"[NDK clang]",StringComparison.OrdinalIgnoreCase));
                await CheckElf(output,elf,abi.Name);
            }
        }
        async Task Apk()
        {
            bool SameSdk(DevelopmentTool r)=>Discovery.Paths.Equals(r.Sdk,tool.Sdk);
            var java=Get("java",">=11");
            var javac=Get("javac",predicate:r=>Discovery.Paths.Equals(Path.GetDirectoryName(r.Path),Path.GetDirectoryName(java.Path)));
            var linker=Get("aapt2",predicate:SameSdk);
            bool SameBuild(DevelopmentTool r)=>SameSdk(r) && Discovery.Paths.Equals(Path.GetDirectoryName(r.Path),Path.GetDirectoryName(linker.Path));
            var d8=Get("d8",predicate:SameBuild);var zip=Get("zipalign",predicate:SameBuild);var signer=Get("apksigner",predicate:SameBuild);
            await Activate(java,javac,linker,d8,zip,signer);
            var platforms=state.Instruments.Where(r=>r.Id=="platform"&&r.Available && SameSdk(r) &&
                Regex.IsMatch(r.Version,@"^\d{2,3}(\.\d+)?$") && DevelopmentSources.SafeFile(r.Path))
                .OrderByDescending(r=>int.Parse(r.Version.Split('.')[0])).Take(2).ToArray();
            if(platforms.Length==0)throw new Unavailable("Select an installed Android SDK platform with android.jar.");
            Write("Check.java","package local.cog; public final class Check extends android.app.Activity { public static int answer() { return 6*7; } }");
            // Generate a single-use certificate. No developer keystore, identity, password, or network access.
            using var rsa=RSA.Create(2048);
            var request=new CertificateRequest("CN=COG disposable verification",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            using var certificate=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddHours(1));
            Write("test.pem",certificate.ExportCertificatePem());
            byte[] pk=rsa.ExportPkcs8PrivateKey();
            try
            {
                File.WriteAllBytes(FileAt("test.pk8"),pk);
                CryptographicOperations.ZeroMemory(pk);
                foreach(var platform in platforms)
                {
                    string api=platform.Version.Split('.')[0],sub="api"+api;
                    DirectoryAt(sub);
                    string prefix=sub+"\\";
                    Write(prefix+"AndroidManifest.xml","<manifest xmlns:android=\"http://schemas.android.com/apk/res/android\" "+
                        "package=\"local.cog\" android:versionCode=\"1\" android:versionName=\"1.0\"><uses-sdk android:minSdkVersion=\"24\" "+
                        "android:targetSdkVersion=\""+api+"\"/><application android:hasCode=\"true\"><activity android:name=\".Check\" "+
                        "android:exported=\"false\"/></application></manifest>");
                    await Run("Compile Android API "+api,javac.Path,["--release","8","-proc:none","-classpath",platform.Path,"-d",sub,"Check.java"],
                        label:"javac --release 8 -proc:none -classpath [android.jar] -d "+sub+" Check.java");
                    await Run("Create DEX",d8.Path,["--lib",platform.Path,"--min-api","24","--output",sub,prefix+@"local\cog\Check.class"],
                        timeout:90,label:"d8 --lib [android.jar] --min-api 24 --output [test] Check.class");
                    await Run("Link manifest",linker.Path,["link","-I",platform.Path,"--manifest",prefix+"AndroidManifest.xml","-o",prefix+"base.apk"],
                        label:"aapt2 link -I [android.jar] --manifest AndroidManifest.xml -o base.apk");
                    using(var archive=ZipFile.Open(FileAt(prefix+"base.apk"),ZipArchiveMode.Update))
                        archive.CreateEntryFromFile(FileAt(prefix+"classes.dex"),"classes.dex",CompressionLevel.NoCompression);
                    level=VerificationLevel.Compilation;
                    await Run("Align APK",zip.Path,["-f","-P","16","4",prefix+"base.apk",prefix+"aligned.apk"]);
                    await Run("Sign disposable APK",signer.Path,["sign","--key","test.pk8","--cert","test.pem","--out",prefix+"test.apk",prefix+"aligned.apk"]);
                    await Run("Check APK signature",signer.Path,["verify","--verbose",prefix+"test.apk"],"Verifies");
                    await Run("Check alignment",zip.Path,["-c","-P","16","4",prefix+"test.apk"]);
                    string badging=await Run("Inspect APK manifest",linker.Path,["dump","badging",prefix+"test.apk"],"local.cog");
                    Check("Manifest target",badging.Contains("targetSdkVersion:'"+api+"'"),"Manifest specifies Android API "+api+".");
                    using var signed=ZipFile.OpenRead(FileAt(prefix+"test.apk"));
                    var dex=signed.GetEntry("classes.dex");
                    Check("APK structure",signed.GetEntry("AndroidManifest.xml") is {Length:>0} && dex is {Length:>110 and <4194304},
                        "The signed package contains the manifest and DEX.");
                    using var input=dex!.Open();byte[] content=new byte[dex.Length];input.ReadExactly(content);
                    Check("DEX contents",content.AsSpan(0,4).SequenceEqual("dex\n"u8) &&
                        Encoding.ASCII.GetString(content).Contains("Llocal/cog/Check;"),"The test activity is present in classes.dex.");
                    targets.Add("Android API "+api);
                }
                level=VerificationLevel.Target;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(pk);
                File.Delete(FileAt("test.pk8"));
            }
        }
    }
}
