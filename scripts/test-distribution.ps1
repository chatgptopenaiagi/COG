#requires -Version 7.4
# Exercise real Windows packages with private profiles and a unique Inno identity.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9-]{0,40}$')][string]$RunName,
    [ValidateSet('Setup','Upgrade','Portable','Single','Regression','All')][string]$Suite='All',
    [string]$LegacyInstaller,
    [string]$PackageCache,
    [string[]]$Codex,
    [switch]$TestMxc,
    [switch]$CheckUpdates,
    [switch]$Programming,
    [switch]$CheckNotices
)
$ErrorActionPreference='Stop'
if(!$IsWindows -or ![Environment]::Is64BitProcess){throw 'Use PowerShell 7 on Windows x64.'}
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
. (Join-Path $PSScriptRoot 'Candidate.ps1')
$candidate=Read-CogCandidate $root $RunName
$folder=$candidate.Folder
$release=Join-Path $folder 'release'
$evidence=Join-Path $folder 'evidence'
$info=Get-Content -LiteralPath (Join-Path $evidence 'build.json') -Raw | ConvertFrom-Json
if($info.version -ne '3.0.0' -or $info.rid -ne 'win-x64'){throw 'This suite is for COG 3.0.0 on win-x64.'}
$manifest=Join-Path $evidence 'payload.json'
$setup=Join-Path $release 'COG-Setup-3.0.0-win-x64.exe'
$zip=Join-Path $release 'COG-Portable-3.0.0-win-x64.zip'
$single=Join-Path $release 'COG-3.0.0-win-x64.exe'
$run=[guid]::NewGuid().ToString('N')
$temp=[IO.Directory]::CreateTempSubdirectory("COG-validation-$run-").FullName
$output=(New-Item -ItemType Directory -Path (Join-Path $evidence "test-$Suite-$run")).FullName
$checks=[Collections.Generic.List[object]]::new()
function Assert-CogDistribution([string]$Label,[bool]$Passed){
    $checks.Add([pscustomobject]@{name=$Label;passed=$Passed})
    if(!$Passed){throw "Distribution check failed - $Label"}
    Write-Host "PASS $Label"
}
function Get-CogDigest([string]$Path){
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Confirm-CogPayload([string]$Directory,[string]$Kind){
    $actual=@(Get-ChildItem -LiteralPath $Directory -Recurse -Force -File |
        Where-Object {$Kind -ne 'Setup' -or $_.Name -notmatch '^unins[0-9]{3}\.(exe|msg|dat)$'})
    Assert-CogDistribution "$Kind file count" ($actual.Count -eq $expected.Count)
    foreach($item in $actual){
        $relative=[IO.Path]::GetRelativePath($Directory,$item.FullName).Replace('\','/')
        if(!$expected.ContainsKey($relative) -or $item.Length -ne $expected[$relative].length -or
           (Get-CogDigest $item.FullName) -ne $expected[$relative].sha256){
            throw "Unexpected or modified $Kind file $relative"
        }
    }
    Assert-CogDistribution "$Kind matches all $($actual.Count) published file hashes and sizes" $true
}
function Invoke-CogWindowTest([string]$Path,[string]$Kind){
    $report=Join-Path $output "$Kind-window.json"
    $options=@{Exe=$Path;Report=$report;ExerciseLaunch=$true}
    if($Kind -eq 'Single'){
        $options['FirstStart']=$true
        $options['StandardRights']=$true
        $options['Programming']=$Programming.IsPresent
        if($PackageCache){$options['PackageCache']=$PackageCache}
    }else{
        $options['MachinePath']=$true
        $options['CheckUpdates']=$CheckUpdates.IsPresent
    }
    if($CheckNotices){$options['CheckNotices']=$true}
    & (Join-Path $PSScriptRoot 'window-smoke.ps1') @options
    $result=Get-Content -LiteralPath $report -Raw|ConvertFrom-Json
    Assert-CogDistribution "$Kind Windows GUI, independent console launch and clean exit" (
        $result.checks.Count -gt 20 -and @($result.checks|Where-Object {!$_.passed}).Count -eq 0)
}
function Invoke-CogSetupTest([switch]$Upgrade) {
    $id=[guid]::NewGuid().ToString('N')
    $base=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'COG-Validation'
    $destination=Join-Path $base $id
    # Inno shortens long AppIds and appends a checksum. Only accept a new
    # validation key for this exact private path, never the existing COG key.
    $branch='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall'
    $prefix='{7753BE22-A4DA-4C3F-A471-2D6DC2B984F3}-validatio'
    $before=@(Get-ChildItem -LiteralPath $branch -ErrorAction SilentlyContinue|ForEach-Object {$_.PSChildName})
    $links=@('Programs','DesktopDirectory')|ForEach-Object {Join-Path ([Environment]::GetFolderPath($_)) "COG Validation $id.lnk"}
    foreach($path in @($destination)+$links){
        if(Test-Path -LiteralPath $path){throw 'An unrelated file or installation already uses the test name.'}
    }
    if((Test-Path -LiteralPath $base) -and (Get-Item -LiteralPath $base).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){
        throw 'A linked test directory is not supported.'
    }
    $arguments=@('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/NOCLOSEAPPLICATIONS','/NORESTARTAPPLICATIONS',
        ('/COGVALIDATION='+$id),('/DIR="'+$destination+'"'),('/LOG="'+(Join-Path $temp 'setup.log')+'"'))
    $first=$setup
    if($Upgrade){
        if(!$LegacyInstaller){throw 'Supply the published v2.0.0 validation installer.'}
        $first=(Resolve-Path -LiteralPath $LegacyInstaller).Path
        Assert-CogDistribution 'Published COG 2.0.0 installer SHA-256' (
            (Get-CogDigest $first) -eq '4cf83fd362cfecb942eb6f5bced4ca3e23875840b3969be13e6012428e65e946')
    }
    $process=Start-Process -FilePath $first -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    Assert-CogDistribution 'Installer returned success without restarting or closing applications' ($process.ExitCode -eq 0)
    $uninstaller=Join-Path $destination 'unins000.exe'
    $application=Join-Path $destination 'COG.exe'
    $found=@(Get-ChildItem -LiteralPath $branch|Where-Object {$_.PSChildName.StartsWith($prefix) -and $_.PSChildName -notin $before}|
        ForEach-Object {Get-ItemProperty -LiteralPath $_.PSPath}|
        Where-Object {$_.InstallLocation -and [IO.Path]::GetFullPath($_.InstallLocation).TrimEnd('\') -eq $destination})
    if($found.Count -ne 1){throw 'Expected one new validation registration at the private test path.'}
    $uninstall=$found[0]
    $uninstallKey=$uninstall.PSPath
    if([IO.Path]::GetFullPath($uninstall.InstallLocation).TrimEnd('\') -ne $destination -or
        $uninstall.UninstallString.Trim('"') -ne $uninstaller -or !(Test-Path -LiteralPath $uninstaller -PathType Leaf)){
        throw 'Stop. Uninstaller did not match the unique validation identity.'
    }
    $recorded=Get-CogDigest $uninstaller
    $primaryFailure=$null
    try{
        if($Upgrade){
            Assert-CogDistribution 'Legacy validation installation registered separately' (
                $uninstall.DisplayVersion -eq '2.0.0' -and (Get-Item -LiteralPath $application).VersionInfo.FileMajorPart -eq 2)
            $legacyModule=Join-Path $destination 'mscordaccore_amd64_amd64_10.0.1526.53008.dll'
            Assert-CogDistribution 'Previous runtime-specific debugging module matches the signed Microsoft binary' (
                (Get-CogDigest $legacyModule) -eq '3eb536b8bd054c0b4a19332d25ffc90787f307b0367bae4dc222417d8107d247' -and
                (Get-AuthenticodeSignature -LiteralPath $legacyModule).Status -eq 'Valid')
            $child=Join-Path $PSHOME 'pwsh.exe'
            $fixture=Join-Path $PSScriptRoot 'check-upgrade-profile.ps1'
            & $child -NoLogo -NoProfile -NonInteractive -File $fixture -ValidationId $id -TemporaryDirectory $temp -Major 2
            Assert-CogDistribution 'Legacy assembly created a synthetic vault and settings profile' ($LASTEXITCODE -eq 0)
            $arguments[-1]='/LOG="'+(Join-Path $temp 'upgrade.log')+'"'
            $process=Start-Process -FilePath $setup -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
            $uninstall=Get-ItemProperty -LiteralPath $uninstallKey
            Assert-CogDistribution 'In-place upgrade kept validation identity and folder' (
                $process.ExitCode -eq 0 -and $uninstall.DisplayVersion -eq '3.0.0' -and
                [IO.Path]::GetFullPath($uninstall.InstallLocation).TrimEnd('\') -eq $destination -and
                $uninstall.UninstallString.Trim('"') -eq $uninstaller)
            $recorded=Get-CogDigest $uninstaller
            Assert-CogDistribution 'Successful upgrade retired only the identified obsolete debugging module' (!(Test-Path -LiteralPath $legacyModule))
            Confirm-CogPayload $destination 'Setup'
            & $child -NoLogo -NoProfile -NonInteractive -File $fixture -ValidationId $id -TemporaryDirectory $temp -Major 3
            Assert-CogDistribution 'Installed COG 3 reads legacy settings, preserves DPAPI and restores selected fields' ($LASTEXITCODE -eq 0)
            return
        }
        Assert-CogDistribution 'Separate per-user uninstall registration' ($uninstall.DisplayVersion -eq '3.0.0')
        Confirm-CogPayload $destination 'Setup'
        $shortcuts=New-Object -ComObject WScript.Shell
        foreach($file in $links){
            Assert-CogDistribution 'Shortcut targets the validation copy' ((Test-Path -LiteralPath $file) -and $shortcuts.CreateShortcut($file).TargetPath -eq $application)
        }
        Invoke-CogWindowTest $application 'Setup'
        $ui=Join-Path $folder 'harness\COG.UiTests\COG.UiTests.exe'
        $report=Join-Path $output 'installed-ui.json'
        & $ui --installed $destination $report
        Assert-CogDistribution 'Installed COG and COG.Core assemblies passed the WPF suite' (
            $LASTEXITCODE -eq 0 -and (Get-Content -LiteralPath $report -Raw|ConvertFrom-Json).failures -eq 0)
        $offline=Join-Path $output 'offline-ui.json'
        & $ui --installed $destination $offline --offline-setup
        Assert-CogDistribution 'Installed first-start window handled simulated publisher and proxy failures' (
            $LASTEXITCODE -eq 0 -and (Get-Content -LiteralPath $offline -Raw|ConvertFrom-Json).failures -eq 0)
        Confirm-CogPayload $destination 'Setup'
    }
    catch{$primaryFailure=$_; throw}
    finally{
        if(Get-Process -Name COG -ErrorAction SilentlyContinue|Where-Object Path -eq $application){
            $failure=if($primaryFailure){" $($primaryFailure.Exception.Message)"}else{''}
            throw "Validation copy still in use. Its registration was retained for safe removal after exit.$failure"
        }
        if([IO.Path]::GetFullPath($uninstaller) -ne (Join-Path $base "$id\unins000.exe") -or
            (Get-CogDigest $uninstaller) -ne $recorded -or (Get-Item -LiteralPath $destination).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){
            throw 'Unexpected change to the test uninstaller. Stopping before removal.'
        }
        $arguments=@('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/LOG="'+(Join-Path $temp 'uninstall.log')+'"'))
        $process=Start-Process -FilePath $uninstaller -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
        Assert-CogDistribution 'Validation uninstaller returned success' ($process.ExitCode -eq 0)
        $left=@(@($uninstallKey,$application,$uninstaller)+$links | Where-Object {Test-Path -LiteralPath $_})
        if(Test-Path -LiteralPath $destination){$left+=@(Get-ChildItem -LiteralPath $destination -File -Recurse -Force)}
        Assert-CogDistribution 'Validation application, shortcuts and registration removed' ($left.Count -eq 0)
    }
}

function Invoke-CogRegressionTest {
    if(!$Codex){throw 'Supply the installed and isolated official CLI paths with -Codex.'}
    foreach($name in 'COG.Tests','COG.InstallTests','COG.LiveTests'){
        $source=Join-Path $folder "harness\$name"
        $local=Join-Path $temp $name
        $null=New-Item -ItemType Directory -Path $local
        foreach($file in Get-ChildItem -LiteralPath $source -File){Copy-Item -LiteralPath $file.FullName -Destination $local}
        foreach($dependency in 'COG.Core.dll','BouncyCastle.Cryptography.dll'){
            $assembly=Join-Path $local $dependency
            Copy-Item -LiteralPath (Join-Path $folder 'publish-3.0.0' $dependency) -Destination $assembly
            Assert-CogDistribution "$name uses the distributed $dependency" ((Get-CogDigest $assembly) -eq $expected[$dependency].sha256)
        }
        $runner=Join-Path $local "$name.exe"
        $report=Join-Path $output "$name.json"
        if($name -eq 'COG.Tests'){& $runner $report}
        if($name -eq 'COG.InstallTests'){& $runner --isolated --development --setup $setup --evidence $report}
        if($name -eq 'COG.LiveTests'){
            $previous=$env:COG_TEST_MXC
            try{
                if($TestMxc){$env:COG_TEST_MXC='1'}
                & $runner $report @Codex
            }finally{$env:COG_TEST_MXC=$previous}
        }
        Assert-CogDistribution "$name regression checks completed" ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $report))
    }
}
$passed=$false
Push-Location $root
try{
    Assert-CogDistribution 'Application payload manifest hash' ((Get-CogDigest $manifest) -eq $info.manifestSha256)
    $expected=@{}
    foreach($item in Get-Content -LiteralPath $manifest -Raw|ConvertFrom-Json){
        if($expected.ContainsKey($item.name)){throw 'Duplicate payload file.'}
        $expected[$item.name]=$item
    }
    Assert-CogDistribution 'Payload size matches build record' ($expected.Count -eq $info.payloadCount)
    Assert-CogDistribution 'Setup hash matches build record' ((Get-CogDigest $setup) -eq $info.setupSha256)
    Assert-CogDistribution 'Portable hash matches build record' ((Get-CogDigest $zip) -eq $info.portableSha256)
    Assert-CogDistribution 'Single-file hash matches build record' ((Get-CogDigest $single) -eq $info.singleSha256)
    if($Suite -in 'Setup','All'){Invoke-CogSetupTest}
    if($Suite -eq 'Upgrade' -or ($Suite -eq 'All' -and $LegacyInstaller)){Invoke-CogSetupTest -Upgrade}
    if($Suite -in 'Portable','All'){
        $portable=Join-Path $temp 'Portable ! & (Zürich) 空'
        [IO.Compression.ZipFile]::ExtractToDirectory($zip,$portable)
        Confirm-CogPayload $portable 'Portable'
        Invoke-CogWindowTest (Join-Path $portable 'COG.exe') 'Portable'
        Confirm-CogPayload $portable 'Portable'
    }
    if($Suite -in 'Single','All'){
        $destination=(New-Item -ItemType Directory -Path (Join-Path $temp 'Standalone 日本語')).FullName
        $copy=Join-Path $destination ([IO.Path]::GetFileName($single))
        Copy-Item -LiteralPath $single -Destination $copy
        Assert-CogDistribution 'Single-file executable is alone in a new directory' (
            (Get-CogDigest $copy) -eq $info.singleSha256 -and @(Get-ChildItem -LiteralPath $destination).Count -eq 1)
        Invoke-CogWindowTest $copy 'Single'
    }
    if($Suite -in 'Regression','All'){Invoke-CogRegressionTest}
    Assert-CogDistribution 'Build still matches the inputs and package manifest' ((Read-CogCandidate $root $RunName).Id -ceq $candidate.Id)
    $passed=$true
}
finally{
    Pop-Location
    $results=@(Get-CogFileList $output @(Get-ChildItem -LiteralPath $output -Filter '*.json' -File))
    [pscustomobject]@{
        utc=[datetime]::UtcNow.ToString('o');suite=$Suite;passed=$passed;checks=$checks;candidate=$candidate.Id
        results=$results
        upgrade=($Suite -eq 'Upgrade' -or ($Suite -eq 'All' -and [bool]$LegacyInstaller))
        sandboxWrite=[bool]$TestMxc;updates=[bool]$CheckUpdates;notices=[bool]$CheckNotices
        setup=$info.setupSha256;portable=$info.portableSha256;single=$info.singleSha256
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $output 'distribution.json') -Encoding utf8NoBOM
    Write-Output "Distribution verification record $Suite-$run"
}
