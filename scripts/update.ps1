#Requires -Version 5.1
. (Join-Path $PSScriptRoot 'common.ps1')
Assert-Administrator; Assert-Payload
Invoke-Maintenance {
    $previous = Get-ManagedRelease
    $release = New-Release
    $running = (Get-ScheduledTask -TaskName $taskName -TaskPath '\').State -eq 'Running'
    Stop-Server
    try { $backup = New-Backup $previous } catch { if ($running) { Start-Server }; throw }
    try {
        Register-ServerTask $release
        Start-Server
        Wait-Health
        Write-Output "Updated. Backup: $backup"
    } catch {
        Stop-Server
        throw "Update failed. Server left stopped. Restore the complete backup: $backup"
    }
}
