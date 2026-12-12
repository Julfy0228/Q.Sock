#Requires -Version 5.1
param([Parameter(Mandatory=$true)][string]$Archive)
. (Join-Path $PSScriptRoot 'common.ps1')
Assert-Administrator
Invoke-Maintenance {
    $previous = Get-ManagedRelease
    $source = (Resolve-Path -LiteralPath $Archive).Path
    if ((Read-Host 'Restore trusted archive including executable and private data? Type RESTORE') -cne 'RESTORE') { throw 'Cancelled.' }
    Initialize-PrivateDirectory -Path $backupRoot -LocalServiceRights ([Security.AccessControl.FileSystemRights]0)
    $stage = Join-Path $backupRoot ([guid]::NewGuid().ToString('N')+'.restore')
    try {
        Expand-SafeBackup $source $stage
        $id = [DateTime]::UtcNow.ToString('yyyyMMddHHmmss') + '-' + [guid]::NewGuid().ToString('N')
        $release = Join-Path $releases $id
        Copy-Item -LiteralPath (Join-Path $stage 'server') -Destination $release -Recurse
        $restored = "$instance.restore-$id"
        Initialize-PrivateDirectory -Path $restored -LocalServiceRights ReadAndExecute
        Get-ChildItem -LiteralPath (Join-Path $stage 'instance') -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $restored -Recurse -Force
        }
        Stop-Server
        $backup = New-Backup $previous
        Move-Item -LiteralPath $instance -Destination "$instance.before-$id"
        Move-Item -LiteralPath $restored -Destination $instance
        Protect-Instance
        try {
            Register-ServerTask $release
            Start-Server
            Wait-Health
            Write-Output "Restored. Pre-restore backup: $backup"
        } catch { Stop-Server; throw "Restore failed. Server stopped. Pre-restore backup: $backup" }
    } finally { if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force } }
}
