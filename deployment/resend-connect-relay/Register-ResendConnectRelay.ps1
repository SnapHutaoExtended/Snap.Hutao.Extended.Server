param(
    [Parameter(Mandatory = $true)][string] $DeploymentRoot,
    [Parameter(Mandatory = $true)][string] $Executable,
    [Parameter(Mandatory = $true)][ValidatePattern('^[A-F0-9]{64}$')][string] $ExpectedSha256,
    [Parameter(Mandatory = $true)][ValidatePattern('^[A-F0-9]{40}$')][string] $ExpectedSignerThumbprint
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$base = (Resolve-Path -LiteralPath $DeploymentRoot -ErrorAction Stop).ProviderPath
$directory = Join-Path $base 'resend-connect-relay'
$installed = Join-Path $directory 'ResendConnectRelay.exe'
$taskName = 'Example-ResendRelay'
$dockerConfig = Join-Path $base 'docker-config'
if (Test-Path -LiteralPath $dockerConfig -PathType Container) { $env:DOCKER_CONFIG = $dockerConfig }
Set-Location -LiteralPath $base

$baseItem = Get-Item -LiteralPath $base
if ($baseItem.FullName -cne $base -or $baseItem.Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'Unexpected deployment base'
}
if (Test-Path -LiteralPath $directory) { throw 'Relay deployment directory already exists' }
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) { throw 'Relay task already exists' }
if (Get-NetTCPConnection -LocalPort 18088 -State Listen -ErrorAction SilentlyContinue) { throw 'Relay port already in use' }
if ((Get-FileHash -LiteralPath $Executable).Hash -cne $ExpectedSha256) { throw 'Relay binary hash differs' }
$signature = Get-AuthenticodeSignature -LiteralPath $Executable
if ($signature.SignatureType -ne 'Authenticode' -or $signature.SignerCertificate.Thumbprint -cne $ExpectedSignerThumbprint) {
    throw 'Relay signer differs from the verified signing artifact'
}
if ($signature.Status -ne 'Valid' -and
    ($signature.Status -ne 'UnknownError' -or $signature.StatusMessage -notmatch 'trusted root authority')) {
    throw 'Relay Authenticode signature is invalid'
}

$null = New-Item -ItemType Directory -Path $directory
$acl = New-Object Security.AccessControl.DirectorySecurity
$acl.SetAccessRuleProtection($true, $false)
foreach ($entry in @(@('S-1-5-18', 'FullControl'), @('S-1-5-32-544', 'FullControl'), @('S-1-5-19', 'ReadAndExecute'))) {
    $identity = [Security.Principal.SecurityIdentifier]::new($entry[0])
    $permissions = [Security.AccessControl.FileSystemRights] $entry[1]
    $inheritance = [Security.AccessControl.InheritanceFlags] 'ContainerInherit, ObjectInherit'
    $rule = [Security.AccessControl.FileSystemAccessRule]::new(
        $identity, $permissions, $inheritance, [Security.AccessControl.PropagationFlags]::None,
        [Security.AccessControl.AccessControlType]::Allow)
    $acl.AddAccessRule($rule)
}
Set-Acl -LiteralPath $directory -AclObject $acl
Copy-Item -LiteralPath $Executable -Destination $installed
if ((Get-FileHash -LiteralPath $installed).Hash -cne $ExpectedSha256) { throw 'Installed relay hash differs' }

function Test-Relay {
    $listeners = @(Get-NetTCPConnection -LocalPort 18088 -State Listen -ErrorAction SilentlyContinue)
    if ($listeners.Count -ne 1 -or $listeners[0].LocalAddress -ne '127.0.0.1') {
        throw 'Relay is not confined to Windows loopback'
    }
    $container = docker compose ps -q cloud
    if ($LASTEXITCODE -or $container -notmatch '^[0-9a-f]{64}$') { throw 'Cloud container unavailable' }
    $ErrorActionPreference = 'Continue'
    $tls = @(docker exec $container timeout 10 sh -c 'openssl s_client -proxy host.docker.internal:18088 -connect api.resend.com:443 -servername api.resend.com -verify_hostname api.resend.com -verify_return_error -brief </dev/null' 2>&1)
    $result = $LASTEXITCODE
    if ($result -ne 0 -or ($tls -join ' ') -notmatch 'Verification: OK' -or ($tls -join ' ') -notmatch 'Verified peername: api\.resend\.com') {
        throw 'Cloud container could not establish verified TLS through the loopback relay'
    }
    $wrongTarget = @(docker exec $container timeout 6 sh -c 'openssl s_client -proxy host.docker.internal:18088 -connect example.com:443 -servername example.com -brief </dev/null' 2>&1)
    if ($LASTEXITCODE -eq 0 -or ($wrongTarget -join ' ') -notmatch '403 Forbidden') {
        throw 'Relay did not reject a different CONNECT target'
    }
}

$probe = Start-Process -FilePath $installed -WorkingDirectory $directory -WindowStyle Hidden -PassThru
try {
    Start-Sleep -Seconds 1
    Test-Relay
} finally {
    if (!$probe.HasExited) { Stop-Process -Id $probe.Id }
}

$action = New-ScheduledTaskAction -Execute $installed -WorkingDirectory $directory
$principal = New-ScheduledTaskPrincipal -UserId 'NT AUTHORITY\LOCAL SERVICE' -LogonType ServiceAccount -RunLevel Limited
$trigger = New-ScheduledTaskTrigger -AtStartup
$taskSettings = @{
    ExecutionTimeLimit = [TimeSpan]::Zero
    StartWhenAvailable = $true
    RestartCount = 3
    RestartInterval = New-TimeSpan -Minutes 1
    MultipleInstances = 'IgnoreNew'
}
$settings = New-ScheduledTaskSettingsSet @taskSettings
$null = Register-ScheduledTask -TaskName $taskName -Action $action -Principal $principal -Trigger $trigger -Settings $settings
try {
    Start-ScheduledTask -TaskName $taskName
    Start-Sleep -Seconds 2
    Test-Relay
} catch {
    Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
    throw
}
Write-Output 'Resend relay verified from Docker and running as Local Service on Windows loopback.'
