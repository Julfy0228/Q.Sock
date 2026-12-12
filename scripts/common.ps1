#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
$taskName = 'Q.Sock Server'
$installRoot = Join-Path $env:ProgramFiles 'Q.Sock'
$releases = Join-Path $installRoot 'releases'
$instance = Join-Path $env:ProgramData 'Q.Sock'
$state = Join-Path $instance 'state'
$storage = Join-Path $instance 'storage'
$plugins = Join-Path $instance 'Plugins'
$configuration = Join-Path $instance 'instance.json'
$backupRoot = Join-Path $env:ProgramData 'Q.Sock.Backups'
$payload = Join-Path (Split-Path -Parent $PSScriptRoot) 'server'

function Assert-Administrator {
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run as Administrator.' }
}

function Assert-Payload {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT -or
        [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString() -ne 'X64') { throw 'Windows x64 required.' }
    if (-not (Test-Path -LiteralPath (Join-Path $payload 'Q.Sock.Server.exe') -PathType Leaf) -or
        -not (Test-Path -LiteralPath (Join-Path $payload 'appsettings.json') -PathType Leaf)) { throw 'Extract the complete ZIP.' }
}

function Invoke-Maintenance([scriptblock]$Operation) {
    $mutex = [Threading.Mutex]::new($false,'Global\Q.Sock.Maintenance')
    $locked = $false
    try {
        try { $locked = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $locked = $true }
        if (-not $locked) { throw 'Another Q.Sock maintenance operation is running.' }
        & $Operation
    } finally { if ($locked) { $mutex.ReleaseMutex() }; $mutex.Dispose() }
}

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
        if ($account -eq $localService -and [int]$LocalServiceRights -eq 0) { continue }
        $rights = if ($account -eq $localService) { $LocalServiceRights } else { 'FullControl' }
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
            $account, $rights, 'ContainerInherit,ObjectInherit', 'None', 'Allow'
        ))
    }
    Set-Acl -LiteralPath $Path -AclObject $acl
}


function Protect-Instance {
    Initialize-PrivateDirectory -Path $instance -LocalServiceRights ReadAndExecute
    Initialize-PrivateDirectory -Path $state -LocalServiceRights Modify
    Initialize-PrivateDirectory -Path $storage -LocalServiceRights Modify
    Initialize-PrivateDirectory -Path $plugins -LocalServiceRights ReadAndExecute
}

function Get-HealthUrl {
    $config = Get-Content -LiteralPath $configuration -Raw | ConvertFrom-Json
    $url = [Uri]$config.Urls
    if (-not $url.IsAbsoluteUri -or $url.Scheme -ne 'http' -or
        $url.Host -notin @('127.0.0.1','localhost') -or $url.AbsolutePath -ne '/' -or $url.Query -or $url.Fragment -or $url.UserInfo) {
        throw 'Maintenance requires a single loopback HTTP Urls endpoint.'
    }
    return "http://127.0.0.1:$($url.Port)/health"
}

function Get-ManagedRelease {
    $task = Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction Stop
    if (@($task.Actions).Count -ne 1) { throw 'Custom startup task: use manual maintenance.' }
    $action = $task.Actions[0]
    $release = [IO.Path]::GetFullPath([IO.Path]::GetDirectoryName($action.Execute))
    if (-not $release.StartsWith($releases + '\',[StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetFileName($action.Execute) -ne 'Q.Sock.Server.exe' -or
        $action.Arguments -ne "--InstanceConfiguration `"$configuration`"" -or
        $action.WorkingDirectory -ne $release -or
        -not (Test-Path -LiteralPath $action.Execute -PathType Leaf)) { throw 'Unmanaged startup task.' }
    $c = Get-Content -LiteralPath $configuration -Raw | ConvertFrom-Json
    if ($c.State.Directory -ne $state -or $c.Storage.Directory -ne $storage -or $c.ConnectionStrings.ChatDatabase -or
        ($c.Plugins.Directory -and $c.Plugins.Directory -notin @('Plugins',$plugins)) -or
        (Test-Path (Join-Path $release 'appsettings.Local.json'))) { throw 'Custom data paths/configuration: use manual backup.' }
    foreach ($key in @('State__Directory','Storage__Directory','ConnectionStrings__ChatDatabase','Plugins__Directory','ASPNETCORE_URLS','Urls')) {
        if ([Environment]::GetEnvironmentVariable($key,'Machine')) { throw 'Custom machine environment: use manual backup.' }
    }
    foreach ($root in @($instance,$release)) {
        if ((Get-Item -LiteralPath $root -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Reparse points are not supported.' }
        if (Get-ChildItem -LiteralPath $root -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | Select-Object -First 1) {
            throw 'Reparse points are not supported.'
        }
    }
    [void](Get-HealthUrl)
    return $release
}

function New-Release {
    $target = Join-Path $releases ([DateTime]::UtcNow.ToString('yyyyMMddHHmmss') + '-' + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($releases) | Out-Null
    Copy-Item -LiteralPath $payload -Destination $target -Recurse
    return $target
}

function Register-ServerTask([string]$Release) {
    $action = New-ScheduledTaskAction -Execute (Join-Path $Release 'Q.Sock.Server.exe') -Argument "--InstanceConfiguration `"$configuration`"" -WorkingDirectory $Release
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $principal = New-ScheduledTaskPrincipal -UserId 'LOCALSERVICE' -LogonType ServiceAccount
    $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval ([TimeSpan]::FromMinutes(1)) -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable
    Register-ScheduledTask -TaskName $taskName -TaskPath '\' -Description 'Starts the Q.Sock server at boot.' -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
}

function Stop-Server {
    Disable-ScheduledTask -TaskName $taskName -TaskPath '\' | Out-Null
    if ((Get-ScheduledTask -TaskName $taskName -TaskPath '\').State -eq 'Running') { Stop-ScheduledTask -TaskName $taskName -TaskPath '\' }
    # Disable prevents a task restart while data is being copied.
    Stop-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        $process = Get-CimInstance Win32_Process -Filter "Name='Q.Sock.Server.exe'" | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($releases + '\',[StringComparison]::OrdinalIgnoreCase) }
        if (-not $process) { return }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Q.Sock process did not stop.'
}

function Start-Server {
    Enable-ScheduledTask -TaskName $taskName -TaskPath '\' | Out-Null
    Start-ScheduledTask -TaskName $taskName -TaskPath '\'
}

function Wait-Health {
    $url = Get-HealthUrl
    for ($i=0;$i -lt 45;$i++) {
        try {
            if ((Get-ScheduledTask -TaskName $taskName -TaskPath '\').State -eq 'Running' -and
                (Invoke-WebRequest -UseBasicParsing -Uri $url -TimeoutSec 2).StatusCode -eq 200) { return }
        } catch { }
        Start-Sleep -Seconds 1
    }
    throw 'Server health check failed.'
}

function New-Backup([string]$Release) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Initialize-PrivateDirectory -Path $backupRoot -LocalServiceRights ([Security.AccessControl.FileSystemRights]0)
    $id = [DateTime]::UtcNow.ToString('yyyyMMddHHmmss') + '-' + [guid]::NewGuid().ToString('N')
    $stage = Join-Path $backupRoot ($id + '.stage')
    $temp = Join-Path $backupRoot ($id + '.tmp')
    $destination = Join-Path $backupRoot ($id + '.zip')
    try {
        [IO.Directory]::CreateDirectory($stage) | Out-Null
        Copy-Item -LiteralPath $instance -Destination (Join-Path $stage 'instance') -Recurse -Force
        Copy-Item -LiteralPath $Release -Destination (Join-Path $stage 'server') -Recurse -Force
        [IO.Compression.ZipFile]::CreateFromDirectory($stage,$temp,[IO.Compression.CompressionLevel]::Optimal,$false)
        $zip = [IO.Compression.ZipFile]::OpenRead($temp)
        try {
            if (-not ($zip.Entries | Where-Object {$_.FullName.Replace('\','/') -eq 'instance/instance.json'})) { throw 'Backup missing instance.json.' }
        } finally { $zip.Dispose() }
        Move-Item -LiteralPath $temp -Destination $destination
        return $destination
    } finally {
        if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force }
    }
}

function Expand-SafeBackup([string]$Archive,[string]$Stage) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName.Replace('\','/').TrimEnd('/')
            if ((($entry.ExternalAttributes -shr 16) -band 0xF000) -eq 0xA000) { throw 'Symbolic links are not supported.' }
            if ($name -notmatch '^(instance|server)(/|$)' -or $name -match '(^|/)(\.|\.\.|)(/|$)' -or
                $name -match '[:<>|?*"]' -or ($name.Split('/') | Where-Object { $_ -match '[. ]$' -or $_ -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)' }) -or
                -not $seen.Add($name)) { throw 'Unsafe or duplicate ZIP entry.' }
        }
        if (-not $seen.Contains('instance/instance.json') -or -not $seen.Contains('server/Q.Sock.Server.exe')) { throw 'Incomplete backup.' }
    } finally { $zip.Dispose() }
    [IO.Compression.ZipFile]::ExtractToDirectory($Archive,$Stage)
}
