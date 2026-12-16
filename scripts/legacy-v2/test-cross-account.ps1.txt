param([string]$Harness = "$PSScriptRoot\..\artifacts\v2-security-harness\COG.Tests.exe")
$ErrorActionPreference = 'Stop'
$taskId = [Guid]::NewGuid().ToString('N')
$testAccount = 'COGTest' + $taskId.Substring(0,10)
$testRoot = Join-Path $env:ProgramData ('COG-security-' + $taskId)
$expectedRoot = [IO.Path]::GetFullPath($testRoot)
$reportPath = Join-Path $PSScriptRoot '..\artifacts\v2-cross-account-tests.json'
$createdSid = $null
try {
    New-Item -ItemType Directory -Path $testRoot | Out-Null
    $readRule = New-Object Security.AccessControl.FileSystemAccessRule([Security.Principal.SecurityIdentifier]'S-1-5-32-545','ReadAndExecute','ContainerInherit,ObjectInherit','None','Allow')
    $acl = Get-Acl -LiteralPath $testRoot; $acl.AddAccessRule($readRule); Set-Acl -LiteralPath $testRoot -AclObject $acl
    & $Harness --cross-user-seed $testRoot
    if($LASTEXITCODE -ne 0){throw 'Synthetic vault seeding failed'}
    $bin = Join-Path $testRoot 'bin'; New-Item -ItemType Directory -Path $bin | Out-Null
    Get-ChildItem -LiteralPath (Split-Path -Parent $Harness) -File | Copy-Item -Destination $bin
    $randomBytes = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Fill($randomBytes)
    $testPassword = ConvertTo-SecureString ([Convert]::ToBase64String($randomBytes)+'aA1!') -AsPlainText -Force
    [Array]::Clear($randomBytes,0,$randomBytes.Length)
    $account = New-LocalUser -Name $testAccount -Password $testPassword -Description 'Temporary COG synthetic DPAPI test'
    $createdSid = $account.SID.Value
    $usersGroup = Get-LocalGroup -SID 'S-1-5-32-545'; Add-LocalGroupMember -Group $usersGroup -Member $account
    $output = Join-Path $testRoot 'result'; New-Item -ItemType Directory -Path $output | Out-Null
    $acl = Get-Acl -LiteralPath $output
    $writeRule = New-Object Security.AccessControl.FileSystemAccessRule($account.SID,'Modify','ContainerInherit,ObjectInherit','None','Allow')
    $acl.AddAccessRule($writeRule); Set-Acl -LiteralPath $output -AclObject $acl
    $credential = New-Object Management.Automation.PSCredential("$env:COMPUTERNAME\$testAccount",$testPassword)
    $probe = Join-Path $output 'probe.json'
    $process = Start-Process -FilePath (Join-Path $bin 'COG.Tests.exe') -ArgumentList @('--cross-user-probe',('"'+$testRoot+'"'),('"'+$probe+'"')) -Credential $credential -LoadUserProfile -WindowStyle Hidden -PassThru
    if(!$process.WaitForExit(30000)){Stop-Process -Id $process.Id; throw 'Cross-account probe timed out'}
    if(!(Test-Path -LiteralPath $probe)){throw 'Cross-account probe did not produce evidence'}
    $evidence = Get-Content -LiteralPath $probe -Raw | ConvertFrom-Json
    $checks = @($evidence.psobject.Properties | ForEach-Object { [pscustomobject]@{name=$_.Name;passed=[bool]$_.Value} })
    $failed = @($checks | Where-Object {!$_.passed}).Count
    [pscustomobject]@{dateUtc=[DateTime]::UtcNow.ToString('O');failures=$failed;checks=$checks} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $reportPath
    if($failed -gt 0){throw 'Cross-account protection verification failed'}
    Write-Output 'PASS four cross-account checks: ordinary account, distinct SID, vault ACL denial, DPAPI decryption denial.'
}
finally {
    if($createdSid){
        $ownedAccount = Get-LocalUser -SID $createdSid -ErrorAction SilentlyContinue
        if($ownedAccount -and $ownedAccount.Name -eq $testAccount){Remove-LocalUser -SID $createdSid}
        $ownedProfile = Get-CimInstance Win32_UserProfile -Filter "SID='$createdSid'" -ErrorAction SilentlyContinue
        if($ownedProfile -and !$ownedProfile.Loaded -and [IO.Path]::GetFullPath($ownedProfile.LocalPath).StartsWith([IO.Path]::GetFullPath((Join-Path $env:SystemDrive 'Users'))+[IO.Path]::DirectorySeparatorChar) -and (Split-Path -Leaf $ownedProfile.LocalPath).StartsWith($testAccount)){ $ownedProfile | Remove-CimInstance }
    }
    if([IO.Path]::GetFullPath($testRoot) -eq $expectedRoot -and (Split-Path -Leaf $testRoot) -eq ('COG-security-'+$taskId)) {Remove-Item -LiteralPath $testRoot -Recurse -Force}
    if($testPassword){$testPassword.Dispose()}
}

