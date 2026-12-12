#Requires -Version 5.1
. (Join-Path $PSScriptRoot 'common.ps1')
Assert-Administrator
$release = Get-ManagedRelease
Write-Output "Release: $release"
Get-ScheduledTask -TaskName $taskName -TaskPath '\' | Select-Object TaskName,State
try { Write-Output "Health: $((Invoke-WebRequest -UseBasicParsing -Uri (Get-HealthUrl) -TimeoutSec 5).StatusCode)" } catch { Write-Output 'Health: FAILED' }
Write-Output "Database exists: $(Test-Path (Join-Path $state 'chat.db'))"
Get-PSDrive -PSProvider FileSystem | Select-Object Name,Used,Free
