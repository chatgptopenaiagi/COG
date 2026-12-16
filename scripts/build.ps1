# Windows x64, PowerShell 7. Build into a fresh, private staging area.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Iscc,
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9-]{0,40}$')][string]$RunName='candidate',
    [string]$ToolLauncher
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Candidate.ps1')
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$compiler=(Resolve-Path -LiteralPath $Iscc).Path
if($ToolLauncher){$ToolLauncher=(Resolve-Path -LiteralPath $ToolLauncher).Path}
if(!$IsWindows -or ![Environment]::Is64BitProcess){throw 'Use PowerShell 7 on 64-bit Windows.'}
if([IO.Path]::GetFileName($compiler) -ne 'ISCC.exe'){throw 'Supply the installed Inno Setup compiler.'}
$folder=Join-Path $root "artifacts\$RunName"
if(Test-Path -LiteralPath $folder){throw 'Choose a new RunName. Existing builds are never replaced.'}
$payload=Join-Path $folder 'publish-3.0.0'
$release=Join-Path $folder 'release'
$evidence=Join-Path $folder 'evidence'
$null=New-Item -ItemType Directory -Path $payload,$release,$evidence
function Invoke-CogDotNet([string[]]$Arguments){
    if($ToolLauncher){& $ToolLauncher -Id dotnet -ArgumentList $Arguments}
    else{& dotnet @Arguments}
    if($LASTEXITCODE -ne 0){throw 'A .NET build or publish command failed.'}
}
Push-Location $root
try{
    $inputs=Get-CogInputs $root
    Invoke-CogDotNet @('restore','src/COG.Core','--locked-mode')
    $tools='COG.Tests','COG.UiTests','COG.LiveTests','COG.InstallTests'
    foreach($name in $tools){
        Invoke-CogDotNet @('build',"tests/$name",'-c','Release')
        $test=Join-Path $folder "harness\$name"
        $null=New-Item -ItemType Directory -Path $test
        foreach($extension in '.exe','.dll','.deps.json','.runtimeconfig.json'){
            Copy-Item -LiteralPath "tests/$name/bin/Release/net10.0-windows/$name$extension" -Destination $test
        }
    }
    # Project references may otherwise be considered up to date from a test
    # harness build that recorded an absolute PDB location in the PE header.
    # A scoped tool launcher may forward stdout directly to the host.
    $sdkResult=[IO.Path]::GetTempFileName()
    try {
        Invoke-CogDotNet @('msbuild','src/COG/COG.csproj','-getProperty:MSBuildBinPath,MSBuildVersion',
            "-getResultOutputFile:$sdkResult",'-nologo')
        $sdk=(Get-Content -LiteralPath $sdkResult -Raw|ConvertFrom-Json).Properties.MSBuildBinPath
    } finally { Remove-Item -LiteralPath $sdkResult -Force }
    if(!$sdk -or ![IO.Path]::IsPathFullyQualified($sdk) -or
       !(Test-Path -LiteralPath (Join-Path $sdk 'Microsoft.NET.HostModel.dll') -PathType Leaf)){
        throw 'Cannot locate the selected .NET SDK for single-file verification.'
    }
    $directoryBuild=Join-Path $folder 'build\directory'
    $singleBuild=Join-Path $folder 'build\single'
    Invoke-CogDotNet @('publish','src/COG/COG.csproj','-c','Release','-r','win-x64','--self-contained','true',
        '--artifacts-path',$directoryBuild,'-p:DebugType=none','-p:DebugSymbols=false','-o',$payload)
    $runtime=Get-Content -LiteralPath (Join-Path $payload 'COG.runtimeconfig.json') -Raw | ConvertFrom-Json
    $assets=Get-Content -LiteralPath (Join-Path $directoryBuild 'obj\COG\project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
    foreach($framework in $runtime.runtimeOptions.includedFrameworks){
        $package=$framework.name.ToLowerInvariant()+'.runtime.win-x64\'+$framework.version
        $dir=$assets.packageFolders.Keys | ForEach-Object {Join-Path $_ $package} | Where-Object {Test-Path -LiteralPath $_} | Select-Object -First 1
        if(!$dir){throw 'Runtime pack missing from NuGet cache.'}
        $license=Get-ChildItem -LiteralPath $dir -File -Filter 'LICENSE*' | Select-Object -First 1
        if(!$license){throw 'Missing runtime license.'}
        Copy-Item -LiteralPath $license.FullName -Destination (Join-Path $payload ($framework.name+'.LICENSE.txt'))
        $notices=Join-Path $dir 'THIRD-PARTY-NOTICES.TXT'
        if(Test-Path -LiteralPath $notices){Copy-Item -LiteralPath $notices -Destination (Join-Path $payload ($framework.name+'.THIRD-PARTY-NOTICES.txt'))}
    }
    if((Get-Item (Join-Path $payload 'COG.exe')).VersionInfo.ProductVersion -ne '3.0.0'){throw 'Unexpected product version.'}
    $noticesFile=Join-Path $evidence 'runtime-notices.txt'
    $cryptoKey=$assets.libraries.Keys | Where-Object {$_ -like 'BouncyCastle.Cryptography/*'} | Select-Object -First 1
    if(!$cryptoKey){throw 'Missing the OpenPGP runtime dependency.'}
    $cryptoLock=(Get-Content 'src/COG.Core/packages.lock.json' -Raw | ConvertFrom-Json -AsHashtable).dependencies.Values |
        ForEach-Object {$_['BouncyCastle.Cryptography']} | Where-Object {$_} | Select-Object -First 1
    if(!$cryptoLock -or $assets.libraries[$cryptoKey].sha512 -cne $cryptoLock.contentHash -or
        $cryptoKey -ne ('BouncyCastle.Cryptography/'+$cryptoLock.resolved)){throw 'The OpenPGP dependency does not match the source lock.'}
    $cryptoLicense=$assets.packageFolders.Keys | ForEach-Object {Join-Path $_ $assets.libraries[$cryptoKey].path 'LICENSE.md'} |
        Where-Object {Test-Path -LiteralPath $_} | Select-Object -First 1
    if(!$cryptoLicense){throw 'Missing the OpenPGP dependency license.'}
    Copy-Item -LiteralPath $cryptoLicense -Destination (Join-Path $payload 'BouncyCastle.Cryptography.LICENSE.txt')
    $sections=Get-ChildItem -LiteralPath $payload -Filter '*.txt' -File | Sort-Object Name |
        ForEach-Object {$_.Name+[Environment]::NewLine+[IO.File]::ReadAllText($_.FullName)}
    if($sections.Count -lt 4){throw 'Runtime notice collection is incomplete.'}
    [IO.File]::WriteAllText($noticesFile,($sections -join ([Environment]::NewLine+[Environment]::NewLine)))
    $singleDir=Join-Path $folder 'bundle'
    Invoke-CogDotNet @('publish','src/COG/COG.csproj','-c','Release','-r','win-x64','--self-contained','true',
        '-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true','-p:EnableCompressionInSingleFile=true',
        '--artifacts-path',$singleBuild,"-p:RuntimeNoticeText=$noticesFile",'-p:DebugType=none','-p:DebugSymbols=false','-o',$singleDir)
    $bundleFiles=@(Get-ChildItem -LiteralPath $singleDir -Recurse -File -Force)
    if($bundleFiles.Count -ne 1 -or $bundleFiles[0].Name -ne 'COG.exe' -or
        $bundleFiles[0].VersionInfo.ProductVersion -ne '3.0.0'){throw 'Unexpected single-file payload.'}
    $single=Join-Path $release 'COG-3.0.0-win-x64.exe'
    Copy-Item -LiteralPath $bundleFiles[0].FullName -Destination $single
    & (Join-Path $PSScriptRoot 'check-binaries.ps1') -Payload $payload -Single $single -SdkDirectory $sdk
    $files=@(Get-ChildItem -LiteralPath $payload -Recurse -File -Force|Sort-Object FullName|ForEach-Object{
        $rel=[IO.Path]::GetRelativePath($payload,$_.FullName).Replace('\','/')
        if($_.Extension -notin '.dll','.json','.exe','.txt' -or
            ($_.Extension -eq '.exe' -and $_.Name -notin 'COG.exe','createdump.exe') -or
            ($_.Extension -eq '.json' -and $_.Name -notin 'COG.deps.json','COG.runtimeconfig.json') -or
            ($_.Extension -eq '.txt' -and $_.Name -ne 'BouncyCastle.Cryptography.LICENSE.txt' -and $_.Name -notmatch '^Microsoft\.(WindowsDesktop|NETCore)\.App\.(LICENSE|THIRD-PARTY-NOTICES)\.txt$') -or
            $rel -match 'codex|\.codex|\.dpapi|test[s]?\.exe|browser-profile|^settings\.json$'){throw "Unexpected file in application payload $rel"}
        [pscustomobject]@{name=$rel;length=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}
    })
    $files | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $evidence 'payload.json') -Encoding utf8NoBOM
    $zip=Join-Path $release 'COG-Portable-3.0.0-win-x64.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($payload,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
    & $compiler /Q ('/O'+$release) ('/DPayload='+$payload) 'installer\COG.iss'
    if($LASTEXITCODE -ne 0){throw 'Inno Setup compilation failed.'}
    $setup=Join-Path $release 'COG-Setup-3.0.0-win-x64.exe'
    Copy-Item -LiteralPath $setup -Destination (Join-Path $folder 'COG-Setup.exe')
    Confirm-CogFileList $inputs (Get-CogInputs $root) 'build input'
    $inputs | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $evidence 'inputs.json') -Encoding utf8NoBOM
    $runners=Join-Path $folder 'harness'
    Get-CogFileList $runners (Get-ChildItem -LiteralPath $runners -Recurse -File -Force) |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $evidence 'harness.json') -Encoding utf8NoBOM
    [pscustomobject]@{version='3.0.0';utc=[datetime]::UtcNow.ToString('o');rid='win-x64';payloadCount=$files.Count
        frameworks=$runtime.runtimeOptions.includedFrameworks;setupSha256=(Get-FileHash -LiteralPath $setup).Hash.ToLowerInvariant()
        portableSha256=(Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant()
        singleSha256=(Get-FileHash -LiteralPath $single).Hash.ToLowerInvariant()
        noticesSha256=(Get-FileHash -LiteralPath $noticesFile).Hash.ToLowerInvariant()
        compilerSha256=(Get-FileHash -LiteralPath $compiler).Hash.ToLowerInvariant()
        inputsSha256=Get-CogFileDigest (Join-Path $evidence 'inputs.json')
        harnessSha256=Get-CogFileDigest (Join-Path $evidence 'harness.json')
        manifestSha256=(Get-FileHash -LiteralPath (Join-Path $evidence 'payload.json')).Hash.ToLowerInvariant()
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $evidence 'build.json') -Encoding utf8NoBOM
    $null=Read-CogCandidate $root $RunName
    Write-Output "Staged $($files.Count) files. Run test-distribution.ps1 and test-packages.ps1 before release."
}
finally{Pop-Location}

