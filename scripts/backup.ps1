#Requires -Version 5.1
. (Join-Path $PSScriptRoot 'common.ps1')
Assert-Administrator
Invoke-Maintenance {
    $release = Get-ManagedRelease
    $running = (Get-ScheduledTask -TaskName $taskName -TaskPath '\').State -eq 'Running'
    $enabled = (Get-ScheduledTask -TaskName $taskName -TaskPath '\').Settings.Enabled
    Stop-Server
    try { Write-Output (New-Backup $release) }
    finally { if ($running) { Start-Server } elseif ($enabled) { Enable-ScheduledTask -TaskName $taskName -TaskPath '\' | Out-Null } }
}
