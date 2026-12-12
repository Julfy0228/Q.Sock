#Requires -Version 5.1
[CmdletBinding()]
param([switch]$Check)
. (Join-Path $PSScriptRoot 'common.ps1')
Assert-Payload
if ($Check) { Write-Output 'Windows payload OK'; return }
Assert-Administrator
Invoke-Maintenance {
    if ((Test-Path $instance) -or (Test-Path $installRoot) -or (Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue)) {
        throw 'Existing installation detected. Use update.ps1.'
    }
    $admin = Read-Host 'Administrator login'
    if ($admin -notmatch '^[a-zA-Z0-9._-]{3,32}$') { throw 'Invalid login.' }
    $a = Read-Host 'Administrator password' -AsSecureString
    $b = Read-Host 'Repeat password' -AsSecureString
    $p1 = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($a)
    $p2 = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($b)
    try {
        $password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($p1)
        if ($password.Length -lt 8 -or $password.Length -gt 128 -or $password -cne [Runtime.InteropServices.Marshal]::PtrToStringBSTR($p2)) { throw 'Password mismatch or invalid length.' }
        $port = Read-Host 'Local HTTP port [5000]'
        if (-not $port) { $port = '5000' }
        $number = 0
        if (-not [int]::TryParse($port,[ref]$number) -or $number -lt 1024 -or $number -gt 65535) { throw 'Invalid port.' }
        Protect-Instance
        $config = @{Urls="http://127.0.0.1:$number";State=@{Directory=$state};Storage=@{Directory=$storage};Bootstrap=@{AdminUser=$admin;AdminPassword=$password}}
        $config | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $configuration -Encoding UTF8
        $config.Remove('Bootstrap')
        $password = $null
    } finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($p1)
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($p2)
        $a.Dispose(); $b.Dispose()
    }
    $release = New-Release
    Register-ServerTask $release
    Start-Server
    Wait-Health
    $config | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $configuration -Encoding UTF8
    Write-Output "Installed. Configuration: $configuration. Configure HTTPS and LiveKit separately."
}
