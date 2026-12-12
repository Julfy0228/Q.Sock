#Requires -Version 5.1
. (Join-Path $PSScriptRoot 'common.ps1')
Assert-Administrator
Invoke-Maintenance {
    [void](Get-ManagedRelease)
    if ((Read-Host 'Remove startup task and retain all data and binaries? Type UNINSTALL') -cne 'UNINSTALL') { throw 'Cancelled.' }
    Stop-Server
    Unregister-ScheduledTask -TaskName $taskName -TaskPath '\' -Confirm:$false
    Write-Output 'Task removed. Configuration, binaries, data and backups retained.'
}
