#Requires -Version 5.1
param([Parameter(Mandatory=$true)][string]$Package)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or [Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
    throw 'Disposable GitHub-hosted Windows runner required.'
}
$Package = (Resolve-Path -LiteralPath $Package).Path
$scripts = Join-Path $Package 'scripts'
$testInstance = Join-Path $env:ProgramData 'Q.Sock'
$testBackups = Join-Path $env:ProgramData 'Q.Sock.Backups'
$testInstall = Join-Path $env:ProgramFiles 'Q.Sock'
if ((Test-Path $testInstance) -or (Test-Path $testInstall) -or (Test-Path $testBackups) -or
    (Get-ScheduledTask -TaskName 'Q.Sock Server' -TaskPath '\' -ErrorAction SilentlyContinue)) { throw 'Existing installation detected.' }

# Exercise the real maintenance scripts with deterministic responses to interactive prompts.
# Credentials are disposable test data. No production service or remote host is contacted.
function Read-Host {
    param([string]$Prompt,[switch]$AsSecureString)
    if ($AsSecureString) { return ConvertTo-SecureString 'ci test password' -AsPlainText -Force }
    switch -Wildcard ($Prompt) {
        'Administrator login*' { return 'ciadmin' }
        'Local HTTP port*' { return '15210' }
        '*Type RESTORE*' { return 'RESTORE' }
        '*Type UNINSTALL*' { return 'UNINSTALL' }
        default { throw "Unexpected prompt: $Prompt" }
    }
}
function Test-ServerHealth {
    for ($i=0;$i -lt 30;$i++) {
        try {
            if ((Invoke-WebRequest -UseBasicParsing -Uri 'http://127.0.0.1:15210/health' -TimeoutSec 2).StatusCode -eq 200) { return }
        } catch { }
        Start-Sleep -Seconds 1
    }
    throw 'Health check failed.'
}
function Test-AdministratorLogin {
    $result = Invoke-RestMethod -Uri 'http://127.0.0.1:15210/api/auth/login' -Method Post -ContentType 'application/json' -Body (@{
        userName='ciadmin';password='ci test password';deviceId='maintenance-ci';deviceName='CI'
    } | ConvertTo-Json)
    if (-not $result.accessToken) { throw 'Administrator login failed.' }
}
$marker = Join-Path $testInstance 'storage\maintenance-marker'
try {
    & (Join-Path $scripts 'install.ps1')
    Test-ServerHealth
    Test-AdministratorLogin
    $config = Get-Content -LiteralPath (Join-Path $testInstance 'instance.json') -Raw | ConvertFrom-Json
    if ($config.Bootstrap) { throw 'Bootstrap password was not removed.' }
    Set-Content -LiteralPath $marker -Value 'original' -NoNewline
    & (Join-Path $scripts 'backup.ps1')
    Test-ServerHealth
    $archive = Get-ChildItem -LiteralPath $testBackups -Filter '*.zip' | Select-Object -First 1
    if (-not $archive) { throw 'Backup not found.' }
    & (Join-Path $scripts 'update.ps1')
    Test-ServerHealth
    Test-AdministratorLogin
    if ((Get-Content -LiteralPath $marker -Raw) -ne 'original') { throw 'Attachment data lost during update.' }
    Set-Content -LiteralPath $marker -Value 'changed' -NoNewline
    & (Join-Path $scripts 'restore.ps1') -Archive $archive.FullName
    Test-ServerHealth
    Test-AdministratorLogin
    if ((Get-Content -LiteralPath $marker -Raw) -ne 'original') { throw 'Attachment data not restored.' }
    & (Join-Path $scripts 'doctor.ps1')
    & (Join-Path $scripts 'uninstall.ps1')
    if (Get-ScheduledTask -TaskName 'Q.Sock Server' -TaskPath '\' -ErrorAction SilentlyContinue) { throw 'Task still registered.' }
    if ((Get-Content -LiteralPath $marker -Raw) -ne 'original') { throw 'Uninstall removed data.' }
    Write-Output 'Windows installation, backup, update, restore, doctor and uninstall passed.'
} catch {
    Get-ScheduledTask -TaskName 'Q.Sock Server' -TaskPath '\' -ErrorAction SilentlyContinue | Select-Object TaskName,State | Out-Host
    Get-ScheduledTaskInfo -TaskName 'Q.Sock Server' -TaskPath '\' -ErrorAction SilentlyContinue | Select-Object LastTaskResult,LastRunTime | Out-Host
    throw
}
