#Requires -Version 5.1

[CmdletBinding()]
param([switch]$Check)

$ErrorActionPreference = 'Stop'
$payload = Join-Path (Split-Path -Parent $PSScriptRoot) 'server'
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT -or
    [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString() -ne 'X64') {
    throw 'This archive requires Windows x64.'
}
if (-not (Test-Path -LiteralPath (Join-Path $payload 'Q.Sock.Server.exe') -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $payload 'appsettings.json') -PathType Leaf)) {
    throw 'Extract the entire archive before running install.ps1.'
}
if ($Check) {
    Write-Output 'Windows x64 and the extracted Q.Sock payload are available.'
    return
}

$currentUser = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentUser.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Open Windows PowerShell as Administrator and run install.ps1 again.'
}

$taskName = 'Q.Sock Server'
$releases = Join-Path $env:ProgramFiles 'Q.Sock/releases'
$instance = Join-Path $env:ProgramData 'Q.Sock'
$state = Join-Path $instance 'state'
$storage = Join-Path $instance 'storage'
$plugins = Join-Path $instance 'Plugins'
$configuration = Join-Path $instance 'instance.json'
$version = [DateTime]::UtcNow.ToString('yyyyMMddHHmmss') + '-' + [guid]::NewGuid().ToString('N')
$release = Join-Path $releases $version

function Initialize-PrivateDirectory {
    param(
        [string]$Path,
        [Security.AccessControl.FileSystemRights]$LocalServiceRights
    )

    [IO.Directory]::CreateDirectory($Path) | Out-Null
    $acl = Get-Acl -LiteralPath $Path
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($rule in $acl.Access) {
        $acl.RemoveAccessRuleSpecific($rule)
    }
    $administrators = [Security.Principal.SecurityIdentifier]::new('S-1-5-32-544')
    $system = [Security.Principal.SecurityIdentifier]::new('S-1-5-18')
    $localService = [Security.Principal.SecurityIdentifier]::new('S-1-5-19')
    $acl.SetOwner($administrators)
    foreach ($account in @($administrators, $system, $localService)) {
        $rights = if ($account -eq $localService) { $LocalServiceRights } else { 'FullControl' }
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
            $account, $rights, 'ContainerInherit,ObjectInherit', 'None', 'Allow'
        ))
    }
    Set-Acl -LiteralPath $Path -AclObject $acl
}

Initialize-PrivateDirectory -Path $instance -LocalServiceRights ReadAndExecute
Initialize-PrivateDirectory -Path $state -LocalServiceRights Modify
Initialize-PrivateDirectory -Path $storage -LocalServiceRights Modify
Initialize-PrivateDirectory -Path $plugins -LocalServiceRights ReadAndExecute
if (-not (Test-Path -LiteralPath $configuration)) {
    @{
        Urls = 'http://127.0.0.1:5000'
        State = @{ Directory = $state }
        Storage = @{ Directory = $storage }
    } | ConvertTo-Json | Set-Content -LiteralPath $configuration -Encoding UTF8
}

[IO.Directory]::CreateDirectory($releases) | Out-Null
Copy-Item -LiteralPath $payload -Destination $release -Recurse
$action = New-ScheduledTaskAction -Execute (Join-Path $release 'Q.Sock.Server.exe') `
    -Argument "--InstanceConfiguration `"$configuration`"" -WorkingDirectory $release
$trigger = New-ScheduledTaskTrigger -AtStartup
$principal = New-ScheduledTaskPrincipal -UserId 'LOCALSERVICE' -LogonType ServiceAccount
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -RestartCount 3 -RestartInterval ([TimeSpan]::FromMinutes(1)) -MultipleInstances IgnoreNew `
    -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable
$previousTask = Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue
$previousXml = if ($previousTask) { Export-ScheduledTask -TaskName $taskName -TaskPath '\' }
if ($previousTask.State -eq 'Running') {
    Stop-ScheduledTask -TaskName $taskName -TaskPath '\'
    $stopDeadline = [DateTime]::UtcNow.AddSeconds(15)
    while ((Get-ScheduledTask -TaskName $taskName -TaskPath '\').State -eq 'Running') {
        if ([DateTime]::UtcNow -ge $stopDeadline) {
            throw 'The previous instance did not stop.'
        }
        Start-Sleep -Milliseconds 250
    }
}

try {
    Register-ScheduledTask -TaskName $taskName -TaskPath '\' -Description 'Starts the Q.Sock server at boot.' `
        -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
    Start-ScheduledTask -TaskName $taskName -TaskPath '\'
}
catch {
    if ($previousXml) {
        Register-ScheduledTask -TaskName $taskName -TaskPath '\' -Xml $previousXml -Force | Out-Null
        if ($previousTask.State -eq 'Running') {
            Start-ScheduledTask -TaskName $taskName -TaskPath '\'
        }
    }
    throw
}

Write-Output "Q.Sock startup task registered. Configuration: $configuration"
