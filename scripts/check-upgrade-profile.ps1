#requires -Version 7.4
# Run in a separate process to avoid retaining a loaded DLL during the upgrade.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{32}$')][string]$ValidationId,
    [Parameter(Mandatory)][string]$TemporaryDirectory,
    [Parameter(Mandatory)][ValidateSet(2,3)][int]$Major
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $TemporaryDirectory).Path
if([IO.Path]::GetDirectoryName($root) -ne [IO.Path]::GetTempPath().TrimEnd('\') -or
   [IO.Path]::GetFileName($root) -notmatch '^COG-validation-[a-f0-9]{32}-[a-zA-Z0-9.]+$' -or
   (Get-Item -LiteralPath $root).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){
    throw 'Only the disposable test location is supported.'
}
$directory=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'COG-Validation' $ValidationId
$assembly=Join-Path $directory 'COG.Core.dll'
if((Get-Item -LiteralPath $directory).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
   (Get-Item -LiteralPath $assembly).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
   (Get-Item -LiteralPath $assembly).VersionInfo.FileMajorPart -ne $Major){
    throw 'The assembly is outside the expected version or location.'
}
$profile=Join-Path $root 'Upgrade profile – Zürich'
$marker=Join-Path $root 'synthetic-check.json'
$env:CODEX_HOME=Join-Path $root 'empty-codex-home'
Add-Type -Path $assembly
[Cog.LocalData]::SelectProfile($profile)
$vault=[Cog.Vault]::new($profile)
$store=[Cog.SettingsStore]::new($profile)
function Measure-CogTestValue([string]$Value){
    $bytes=[Text.Encoding]::UTF8.GetBytes($Value)
    try{return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))}
    finally{[Array]::Clear($bytes)}
}
if($Major -eq 2){
    if((Test-Path -LiteralPath $profile) -or (Test-Path -LiteralPath $marker)){throw 'Expected a new validation profile.'}
    [Cog.LocalData]::SecureDirectory($profile)
    $preference=[Cog.Settings]::new()
    $preference.WorkingDirectory=$root
    $preference.DarkTheme=$true
    $preference.ExpertMode=$true
    $preference.PollSeconds=90
    $preference.BrowserPath=Join-Path $root 'Google\Chrome\Application\chrome.exe'
    $preference.UngoogledConfirmed=$true
    $store.Save($preference)
    $preference.PollSeconds=180
    $store.Save($preference)
    $id=[guid]::NewGuid()
    $testValue=[guid]::NewGuid().ToString('N')
    $vault.Save([Cog.Credential]::new($id,'Synthetic upgrade check','test',[Cog.CredentialKind]::ServicePassword,$testValue))
    if($vault.Reveal($id) -cne $testValue -or $store.Backups().Count -ne 1){throw 'Legacy test fixture failed.'}
    [pscustomobject]@{
        key=$id
        test=Measure-CogTestValue $testValue
        settings=$store.Fingerprint
        vault=(Get-FileHash -LiteralPath $vault.FilePath).Hash
        previous=(Get-FileHash -LiteralPath $store.Backups()[0]).Hash
    }|ConvertTo-Json|Set-Content -LiteralPath $marker -Encoding utf8NoBOM
    Write-Output 'Legacy settings, encrypted backup and synthetic DPAPI vault created by the installed version.'
    return
}
if((Get-Item -LiteralPath $profile).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){throw 'Unexpected profile link.'}
$fixture=Get-Content -LiteralPath $marker -Raw|ConvertFrom-Json
$preference=$store.Load()
if($store.Fingerprint -ne $fixture.settings -or !$preference.ExpertMode -or !$preference.DarkTheme -or
   $preference.UngoogledConfirmed -or $preference.WorkingDirectory -ne $root -or $preference.PollSeconds -ne 180 -or
   $preference.SchemaVersion -ne 3){throw 'Settings migration failed or opening the profile changed its contents.'}
if($vault.List().Count -ne 1 -or (Measure-CogTestValue $vault.Reveal([guid]$fixture.key)) -cne $fixture.test){
    throw 'The test credential could not be verified.'
}
$earlier=$store.Backups()[0]
$review=$store.Preview($earlier)
if(!$review.Legacy -or $review.Changes.Name -notcontains 'PollSeconds'){throw 'Legacy backup was not recognized.'}
$store.RestoreSelected($review,[string[]]@('PollSeconds'),$true)
$result=$store.Load()
$new=$store.Backups()|Where-Object {$_ -ne $earlier}|Select-Object -First 1
if($result.PollSeconds -ne 90 -or !$result.ExpertMode -or $result.UngoogledConfirmed -or
   !$store.Verify($new) -or !(Test-Path -LiteralPath ($new+'.sha256')) -or
   (Get-FileHash -LiteralPath $vault.FilePath).Hash -ne $fixture.vault -or
   (Get-FileHash -LiteralPath $earlier).Hash -ne $fixture.previous){throw 'Selective migration or vault preservation failed.'}
Write-Output 'Verified migration, Chrome correction, legacy recovery, new digest and unchanged protected vault.'
