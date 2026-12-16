#requires -Version 7.4
# Inspect a freshly built self-contained directory and the actual compressed EXE.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Payload,
    [Parameter(Mandatory)][string]$Single,
    [Parameter(Mandatory)][string]$SdkDirectory
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Add-Type -LiteralPath (Join-Path $PSScriptRoot 'CogBinaryPrivacy.cs')
$null=[Reflection.Assembly]::LoadFrom((Join-Path $SdkDirectory 'Microsoft.NET.HostModel.dll'))
[long]$offset=0
if(![Microsoft.NET.HostModel.Bundle.Bundler]::IsBundle($Single,[ref]$offset)){throw 'Invalid single-file bundle.'}
$markers=@(@($root,$env:USERPROFILE,$env:TEMP) | Where-Object {$_ -and $_.Length -gt 3})
if($env:COMPUTERNAME.Length -ge 8 -and $env:COMPUTERNAME -match '[-0-9]'){$markers+=$env:COMPUTERNAME}
[CogBinaryPrivacy]::Check($Payload,$Single,$offset,[string[]]$markers)
Write-Output 'PASS No COG debug records or local path markers. Bundled and directory core assemblies match.'
