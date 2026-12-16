# Instrument provider matrix

COG 3.0 includes 163 tool definitions in 16 categories. Of these, 95 offer diagnostic commands and 27 have a controlled workload. The counts describe the compiled catalog. Each scan measures this computer separately.

See the [verification report](VERIFICATION.md) for results on tested hardware and [Development Center guide](UNIVERSAL-DEVELOPMENT-CENTER.md) for scope and trust decisions. A documentation link identifies the upstream project or platform.

- **Identification** describes the highest available identification method. A diagnostic command requires identity review or a trusted file.
- **Workload** names a disposable test in the lab. Target scope describes potential platforms. Only the results recorded for a run establish which targets passed.
- **Setup** names the product or manager that can supply this tool. Some entries are companion files. An existing compatible tool may satisfy the requirement. LLVM and Ollama require WinGet. Android SDK packages, Visual Studio workloads and Rustup repairs can require external approvals.
- **Repair** names the route for reviewing a fix. Reselect or rescan only changes the COG selection. A catalog entry does not guarantee a supported repair on every system.

Regenerate with [export-providers.ps1](../scripts/export-providers.ps1) from a trusted build. No workstation inventory is used.

## AI development

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Codex App Server](https://github.com/openai/codex/tree/main/codex-rs/app-server) | `app-server` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [OpenAI Codex CLI](https://developers.openai.com/codex/) | `codex` | Diagnostic command | Codex | Windows | OpenAI Codex CLI | Installation Center |
| [Codex ACP](https://github.com/agentclientprotocol/codex-acp) | `codex-acp` | Diagnostic command | Acp | Windows | Codex ACP | Installation Center |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) | `llama` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Codex MCP client](https://developers.openai.com/codex/mcp/) | `mcp` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Ollama](https://docs.ollama.com/) | `ollama` | Diagnostic command | No workload | Windows | Ollama | Installation Center |
| [ONNX Runtime](https://onnxruntime.ai/docs/) | `onnx` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [PyTorch](https://pytorch.org/) | `torch` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |

## Android

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [AAPT](https://developer.android.com/tools/) | `aapt` | Diagnostic command | No workload | Android | Discovery only | Reselect or rescan |
| [AAPT2](https://developer.android.com/tools/) | `aapt2` | Diagnostic command | No workload | Android | Discovery only | Reselect or rescan |
| [ADB](https://developer.android.com/tools/) | `adb` | Diagnostic command | No workload | Android | Android SDK manager | Android SDK manager |
| [Android CLI](https://developer.android.com/tools/) | `android` | Diagnostic command | No workload | Android | Android CLI | Installation Center |
| [Android CMake](https://developer.android.com/tools/) | `android-cmake` | Diagnostic command | No workload | Android | Android SDK manager | Android SDK manager |
| [Android Ninja](https://developer.android.com/tools/) | `android-ninja` | Diagnostic command | No workload | Android | Discovery only | Reselect or rescan |
| [Android SDK](https://developer.android.com/tools/) | `android-sdk` | File or metadata | AndroidApk | Android | Android SDK manager | Android SDK manager |
| [APK Analyzer](https://developer.android.com/tools/) | `apkanalyzer` | Diagnostic command | No workload | Android | Discovery only | Reselect or rescan |
| [APK Signer](https://developer.android.com/tools/) | `apksigner` | Diagnostic command | No workload | Android | Discovery only | Reselect or rescan |
| [Virtual device](https://developer.android.com/tools/) | `avd` | File or metadata | No workload | Android | Discovery only | Reselect or rescan |
| [AVD Manager](https://developer.android.com/tools/) | `avdmanager` | Diagnostic command | No workload | Android | Discovery only | Reselect or rescan |
| [Build Tools](https://developer.android.com/tools/) | `build-tools` | File or metadata | No workload | Android | Android SDK manager | Android SDK manager |
| [Bundletool](https://developer.android.com/tools/) | `bundletool` | File or metadata | No workload | Android | Discovery only | Reselect or rescan |
| [Command-line tools](https://developer.android.com/tools/) | `cmdline-tools` | File or metadata | No workload | Android | Android SDK manager | Android SDK manager |
| [D8](https://developer.android.com/tools/) | `d8` | Diagnostic command | No workload | Android | Discovery only | Reselect or rescan |
| [Android Emulator](https://developer.android.com/tools/) | `emulator` | Diagnostic command | No workload | Android | Discovery only | Reselect or rescan |
| [Android NDK](https://developer.android.com/ndk/) | `ndk` | File or metadata | AndroidNdk | Android | Android SDK manager | Android SDK manager |
| [SDK platform](https://developer.android.com/tools/) | `platform` | File or metadata | No workload | Android | Android SDK manager | Android SDK manager |
| [Platform Tools](https://developer.android.com/tools/) | `platform-tools` | File or metadata | No workload | Android | Android SDK manager | Android SDK manager |
| [R8](https://developer.android.com/tools/) | `r8` | File or metadata | No workload | Android | Discovery only | Reselect or rescan |
| [SDK Manager](https://developer.android.com/tools/) | `sdkmanager` | Diagnostic command | No workload | Android | Android SDK manager | Android SDK manager |
| [Android Studio](https://developer.android.com/studio/) | `studio` | File or metadata | No workload | Android | Discovery only | Reselect or rescan |
| [Emulator image](https://developer.android.com/tools/) | `system-image` | File or metadata | No workload | Android | Discovery only | Android SDK manager |
| [Zipalign](https://developer.android.com/tools/) | `zipalign` | File or metadata | No workload | Android | Discovery only | Reselect or rescan |

## C & C++

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [MSVC compiler](https://learn.microsoft.com/en-us/cpp/) | `cl` | Diagnostic command | Cpp | Windows | Visual Studio Build Tools | Installation Center |
| [clang](https://llvm.org/docs/) | `clang` | Diagnostic command | C | Windows | LLVM | Installation Center |
| [clang++](https://llvm.org/docs/) | `clang++` | Diagnostic command | Cpp | Windows | LLVM | Installation Center |
| [CMake](https://cmake.org/documentation/) | `cmake` | Diagnostic command | CMakeNinja | Windows | CMake | Installation Center |
| [CTest](https://cmake.org/documentation/) | `ctest` | Diagnostic command | No workload | Windows | CMake | Installation Center |
| [MSVC dumpbin](https://learn.microsoft.com/en-us/cpp/) | `dumpbin` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [G++](https://gcc.gnu.org/) | `g++` | Diagnostic command | Cpp | Windows | Discovery only | Reselect or rescan |
| [GCC](https://gcc.gnu.org/) | `gcc` | Diagnostic command | C | Windows | Discovery only | Reselect or rescan |
| [GDB](https://www.sourceware.org/gdb/) | `gdb` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [ld.lld](https://llvm.org/docs/) | `ld.lld` | Diagnostic command | No workload | Windows | LLVM | Installation Center |
| [MSVC lib](https://learn.microsoft.com/en-us/cpp/) | `lib` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [MSVC link](https://learn.microsoft.com/en-us/cpp/) | `link` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [lld-link](https://llvm.org/docs/) | `lld-link` | Diagnostic command | No workload | Windows | LLVM | Installation Center |
| [lldb](https://llvm.org/docs/) | `lldb` | Diagnostic command | No workload | Windows | LLVM | Installation Center |
| [llvm-ar](https://llvm.org/docs/) | `llvm-ar` | Diagnostic command | No workload | Windows | LLVM | Installation Center |
| [llvm-objdump](https://llvm.org/docs/) | `llvm-objdump` | Diagnostic command | No workload | Windows | LLVM | Installation Center |
| [llvm-readelf](https://llvm.org/docs/) | `llvm-readelf` | Diagnostic command | No workload | Windows | LLVM | Installation Center |
| [llvm-strip](https://llvm.org/docs/) | `llvm-strip` | Diagnostic command | No workload | Windows | LLVM | Installation Center |
| [Make](https://www.gnu.org/software/make/) | `make` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [MinGW-w64](https://www.mingw-w64.org/) | `mingw` | Diagnostic command | C | Windows | Discovery only | Reselect or rescan |
| [MSYS2](https://www.msys2.org/) | `msys2` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Ninja](https://ninja-build.org/) | `ninja` | Diagnostic command | CMakeNinja | Windows | Ninja | Installation Center |

## Databases

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Database administration](https://www.apachefriends.org/) | `db-admin` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Database backup](https://www.apachefriends.org/) | `db-backup` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Database maintenance](https://www.apachefriends.org/) | `db-maintenance` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Database SDK](https://learn.microsoft.com/en-us/sql/) | `db-sdk` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [JDBC driver](https://www.apachefriends.org/) | `jdbc` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [MariaDB](https://mariadb.com/docs/) | `mariadb` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [MariaDB server](https://mariadb.com/docs/) | `mariadb-server` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [MySQL](https://dev.mysql.com/doc/) | `mysql` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [MySQL server](https://dev.mysql.com/doc/) | `mysql-server` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [ODBC driver](https://learn.microsoft.com/sql/odbc/) | `odbc` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [PHP database console](https://www.apachefriends.org/) | `php-admin` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [PostgreSQL](https://www.postgresql.org/docs/) | `psql` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Python database adapter](https://pypi.org/) | `python-db` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Redis server](https://redis.io/docs/) | `redis` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Redis client](https://redis.io/docs/) | `redis-cli` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [SQL command-line client](https://learn.microsoft.com/en-us/sql/tools/sqlcmd/sqlcmd-utility) | `sqlcmd` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [SQLite](https://sqlite.org/cli.html) | `sqlite` | Diagnostic command | SQLite | Windows | SQLite | Installation Center |
| [SQL Server](https://learn.microsoft.com/en-us/sql/) | `sqlserver` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |

## Flutter & Dart

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Dart SDK](https://dart.dev/tools/) | `dart` | Diagnostic command | Dart | Windows | Dart | Installation Center |
| [Flutter DevTools](https://docs.flutter.dev/tools/devtools/) | `devtools` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Flutter SDK](https://docs.flutter.dev/) | `flutter` | Diagnostic command | Flutter | Windows, Android, Web | Flutter | Installation Center |

## GPU computing

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [CUDA Runtime](https://docs.nvidia.com/) | `cuda-runtime` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [cuDNN](https://docs.nvidia.com/) | `cudnn` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [CUDA toolkit compiler](https://docs.nvidia.com/cuda/) | `nvcc` | Diagnostic command | Cuda | NVIDIA GPU | Discovery only | Reselect or rescan |
| [NVIDIA System Management](https://docs.nvidia.com/deploy/nvidia-smi/) | `nvidia-smi` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Intel oneAPI](https://www.intel.com/content/www/us/en/docs/oneapi-toolkit/installation-guide-windows/latest/overview.html) | `oneapi` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [OpenCL](https://www.khronos.org/opencl/) | `opencl` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [AMD ROCm](https://rocm.docs.amd.com/) | `rocm` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [TensorRT](https://docs.nvidia.com/) | `tensorrt` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |

## Java & JVM

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Gradle](https://docs.gradle.org/) | `gradle` | Diagnostic command | Gradle | Windows | Gradle | Installation Center |
| [Gradle wrapper](https://docs.gradle.org/current/userguide/gradle_wrapper.html) | `gradle-wrapper` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [JAR tool](https://dev.java/learn/) | `jar` | Diagnostic command | No workload | Windows | Java (JDK) | Installation Center |
| [Java runtime](https://dev.java/learn/) | `java` | Diagnostic command | Java | Windows | Java (JDK) | Installation Center |
| [Java compiler](https://dev.java/learn/) | `javac` | Diagnostic command | Java | Windows | Java (JDK) | Installation Center |
| [Kotlin](https://kotlinlang.org/docs/command-line.html) | `kotlin` | Diagnostic command | Kotlin | Windows | Kotlin | Installation Center |
| [Maven](https://maven.apache.org/) | `maven` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |

## JavaScript & web

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Browser developer tools](https://developer.mozilla.org/en-US/docs/Learn_web_development/) | `browser` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Bun](https://bun.sh/docs) | `bun` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Deno](https://docs.deno.com/) | `deno` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Node.js](https://nodejs.org/en/docs) | `node` | Diagnostic command | Node | Windows | Node.js | Installation Center |
| [npm](https://docs.npmjs.com/) | `npm` | Diagnostic command | No workload | Windows | npm | Installation Center |
| [npx](https://docs.npmjs.com/cli/commands/npx) | `npx` | Diagnostic command | No workload | Windows | npx | Installation Center |
| [pnpm](https://pnpm.io/) | `pnpm` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [TypeScript](https://www.typescriptlang.org/docs/) | `typescript` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Yarn](https://yarnpkg.com/) | `yarn` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |

## Languages & science

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Go](https://go.dev/doc/) | `go` | Diagnostic command | Go | Windows | Go | Installation Center |
| [Julia](https://docs.julialang.org/) | `julia` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Jupyter](https://docs.jupyter.org/) | `jupyter` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [R](https://www.r-project.org/) | `r` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Ruby](https://www.ruby-lang.org/en/documentation/) | `ruby` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |

## Microsoft development

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Visual Studio Build Tools](https://learn.microsoft.com/en-us/visualstudio/) | `buildtools` | File or metadata | No workload | Windows | Visual Studio Build Tools | Installation Center |
| [.NET SDK host](https://learn.microsoft.com/en-us/dotnet/core/tools/) | `dotnet` | Diagnostic command | DotNet | Windows | .NET SDK | Installation Center |
| [.NET runtime](https://learn.microsoft.com/en-us/dotnet/core/) | `dotnet-runtime` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [.NET SDK](https://learn.microsoft.com/en-us/dotnet/core/tools/) | `dotnet-sdk` | File or metadata | No workload | Windows | .NET SDK | Installation Center |
| [MSBuild](https://learn.microsoft.com/en-us/visualstudio/msbuild/) | `msbuild` | Diagnostic command | No workload | Windows | Visual Studio Build Tools | Installation Center |
| [NuGet](https://learn.microsoft.com/en-us/nuget/) | `nuget` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [PowerShell](https://learn.microsoft.com/en-us/powershell/) | `powershell` | Diagnostic command | No workload | Windows | PowerShell 7 | Installation Center |
| [Visual Studio](https://learn.microsoft.com/en-us/visualstudio/) | `vs` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Visual Studio developer environment](https://learn.microsoft.com/en-us/cpp/build/building-on-the-command-line) | `vsenv` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Visual Studio Locator](https://github.com/microsoft/vswhere) | `vswhere` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Windows SDK](https://learn.microsoft.com/en-us/windows/apps/windows-sdk/) | `windows-sdk` | File or metadata | No workload | Windows | Visual Studio Build Tools | Installation Center |

## Python

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Anaconda](https://www.anaconda.com/docs/) | `anaconda` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Conda](https://docs.conda.io/) | `conda` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Mamba / Micromamba](https://mamba.readthedocs.io/) | `mamba` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Miniconda](https://www.anaconda.com/docs/getting-started/miniconda/) | `miniconda` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [pip](https://pip.pypa.io/en/stable/) | `pip` | Diagnostic command | No workload | Windows | Python | Installation Center |
| [Poetry](https://python-poetry.org/docs/) | `poetry` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Python launcher](https://docs.python.org/3/using/windows.html) | `py` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Python interpreter](https://docs.python.org/3/) | `python` | Diagnostic command | Python | Windows | Python | Installation Center |
| [uv](https://docs.astral.sh/uv/) | `uv` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Python virtual environment](https://docs.python.org/3/library/venv.html) | `venv` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |

## Rust

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Cargo](https://rust-lang.github.io/rustup/) | `cargo` | Diagnostic command | Cargo | Windows, Installed targets | Cargo | Installation Center |
| [Cargo fmt](https://rust-lang.github.io/rustup/) | `cargo-fmt` | Diagnostic command | No workload | Windows, Installed targets | Rust toolchain | Reselect or rescan |
| [Clippy](https://rust-lang.github.io/rustup/) | `clippy` | Diagnostic command | No workload | Windows, Installed targets | Rust toolchain | Rustup or private toolchain |
| [Rust target library](https://rust-lang.github.io/rustup/cross-compilation.html) | `rust-target` | File or metadata | No workload | Target dependent | Discovery only | Reselect or rescan |
| [Rust compiler](https://rust-lang.github.io/rustup/) | `rustc` | Diagnostic command | Rust | Windows, Installed targets | Rust | Installation Center |
| [Rustdoc](https://rust-lang.github.io/rustup/) | `rustdoc` | Diagnostic command | No workload | Windows, Installed targets | Rust toolchain | Reselect or rescan |
| [Rustfmt](https://rust-lang.github.io/rustup/) | `rustfmt` | Diagnostic command | No workload | Windows, Installed targets | Rust toolchain | Rustup or private toolchain |
| [Rustup](https://rust-lang.github.io/rustup/) | `rustup` | Diagnostic command | No workload | Windows, Installed targets | Rust | Installation Center |

## Source control

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [GitHub CLI](https://cli.github.com/manual/) | `gh` | Diagnostic command | No workload | Windows | GitHub CLI | Installation Center |
| [Git](https://git-scm.com/doc) | `git` | Diagnostic command | Git | Windows | Git | Installation Center |
| [Git Credential Manager](https://github.com/git-ecosystem/git-credential-manager) | `git-credential` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Git LFS](https://git-lfs.com/) | `git-lfs` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [OpenSSH](https://www.openssh.com/) | `ssh` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |

## Virtualization

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Development container](https://containers.dev/) | `devcontainer` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Docker](https://docs.docker.com/) | `docker` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Hyper-V](https://learn.microsoft.com/en-us/virtualization/) | `hyperv` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Podman](https://podman.io/) | `podman` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Windows Subsystem for Linux](https://learn.microsoft.com/en-us/windows/wsl/) | `wsl` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |

## Web development

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Composer](https://getcomposer.org/doc/) | `composer` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Local certificate manager](https://github.com/FiloSottile/mkcert) | `mkcert` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [OpenSSL](https://docs.openssl.org/) | `openssl` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [PEAR](https://pear.php.net/) | `pear` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Perl](https://www.perl.org/) | `perl` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [PHP CGI](https://www.php.net/) | `php-cgi` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [PHP extension](https://www.php.net/manual/en/extensions.php) | `php-extension` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |

## Web servers

| Tool | ID | Identification | Workload | Target scope | Setup | Repair |
|---|---|---|---|---|---|---|
| [Apache HTTP Server](https://httpd.apache.org/) | `apache` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [FileZilla Server](https://filezilla-project.org/) | `ftp-server` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [IIS](https://www.iis.net/) | `iis` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Local mail utility](https://www.apachefriends.org/) | `mail-relay` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Mailpit](https://mailpit.axllent.org/) | `mailpit` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Mercury Mail](https://www.apachefriends.org/) | `mercury` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [NGINX](https://nginx.org/) | `nginx` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [PHP](https://www.php.net/) | `php` | Diagnostic command | No workload | Windows | Discovery only | Reselect or rescan |
| [Tomcat](https://tomcat.apache.org/) | `tomcat` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Tomcat native library](https://tomcat.apache.org/native-doc/) | `tomcat-native` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [Webalizer](https://www.apachefriends.org/) | `webalizer` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [XAMPP](https://www.apachefriends.org/) | `xampp` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
| [XAMPP dashboard](https://www.apachefriends.org/) | `xampp-dashboard` | File or metadata | No workload | Windows | Discovery only | Reselect or rescan |
