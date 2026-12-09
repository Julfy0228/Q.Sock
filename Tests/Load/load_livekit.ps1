# Нагрузочное испытание SFU LiveKit с реальными синтетическими медиапотоками.
# Требует официальный LiveKit CLI: https://docs.livekit.io/home/cli/cli/
#
# Запуск (PowerShell, из корня Q.Sock):
#   ./Tests/Load/load_livekit.ps1 -Url wss://media.example.test -ApiKey devkey -ApiSecret <секрет> -Room media-load
#
# Ступени по ТЗ: 5, 15 и 30 участников; затем длительный прогон при максимальной нагрузке.
# Считается, что у установленной версии CLI фактическая семантика параметров проверена
# отдельно (lk --help); при расхождении скорректируйте аргументы publish ниже.

param(
    [Parameter(Mandatory = $true)][string] $Url,
    [Parameter(Mandatory = $true)][string] $ApiKey,
    [Parameter(Mandatory = $true)][string] $ApiSecret,
    [string] $Room = "media-load",
    [int[]] $Steps = @(5, 15, 30),
    [int] $SoakSeconds = 600,
    [int] $VideoWidth = 1280,
    [int] $VideoHeight = 720,
    [string] $ReportPath = "artifacts/verification/livekit-load.md"
)

$ErrorActionPreference = "Stop"

function Find-Cli {
    foreach ($name in @("lk", "livekit-cli")) {
        if (Get-Command $name -ErrorAction SilentlyContinue) {
            return (Get-Command $name).Source
        }
    }
    throw "LiveKit CLI не найден. Установите его по https://docs.livekit.io/home/cli/cli/ и повторите."
}

function Publish-Participant([string] $Cli, [string] $Url, [string] $ApiKey, [string] $ApiSecret, [string] $Room, [string] $Identity, [int] $Width, [int] $Height, [int] $Seconds) {
    # CLI создаёт комнату и публикует синтетические аудио- и видеодорожки.
    $arguments = @(
        "publish",
        "--url", $Url,
        "--api-key", $ApiKey,
        "--api-secret", $ApiSecret,
        "--room", $Room,
        "--identity", $Identity,
        "--audio",
        "--video",
        "--video-width", $Width,
        "--video-height", $Height,
        "--duration", $Seconds
    )
    $process = Start-Process -FilePath $Cli -ArgumentList $arguments -PassThru -NoNewWindow
    return $process
}

$cli = Find-Cli
"LiveKit CLI: $cli" | Out-Host
New-Item -ItemType Directory -Force -Path (Split-Path $ReportPath -Parent) | Out-Null
$report = @()
$report += "# Нагрузочное испытание LiveKit SFU"
$report += ""
$report += "- Адрес: $Url"
$report += "- Комната: $Room"
$report += "- Ступени: $($Steps -join ', ') участников"
$report += "- Длительный прогон: $SoakSeconds c при $($Steps[-1]) участниках"
$report += ""
$report += "Синтетическая видеодорожка не доказывает работу захвата экрана конкретного клиента."
$report += ""

$started = Get-Date
foreach ($step in $Steps) {
    $label = Get-Date -Format "HH:mm:ss"
    "Ступень ${step}: запуск $step публикующих участников..." | Out-Host
    $participants = @()
    for ($index = 1; $index -le $step; $index++) {
        $participants += Publish-Participant -Cli $cli -Url $Url -ApiKey $ApiKey -ApiSecret $ApiSecret -Room $Room -Identity "load-$step-$index" -Width $VideoWidth -Height $VideoHeight -Seconds $SoakSeconds
    }
    Start-Sleep -Seconds 60
    $alive = ($participants | Where-Object { -not $_.HasExited }).Count
    $report += "| $label | ступень $step | живых подключений: $alive / $step |" | Out-Host
    $report += "| $label | ступень $step | живых подключений: $alive / $step |"
    # Пока ступень держится, наблюдаем ошибки подключения по кодам возврата.
    foreach ($process in $participants) {
        if ($process.HasExited -and $process.ExitCode -ne 0) {
            $report += "| $label | ступень $step | ошибка: participant завершился с кодом $($process.ExitCode) |"
        }
    }
    # Переход к следующей ступени: снимаем текущую нагрузку.
    foreach ($process in $participants) {
        if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue }
    }
    Wait-Process -Id ($participants.Id) -ErrorAction SilentlyContinue -Timeout 30
}

# Длительный прогон при максимальной нагрузке.
"Длительный прогон при $($Steps[-1]) участниках в течение $SoakSeconds с..." | Out-Host
$soak = @()
for ($index = 1; $index -le $Steps[-1]; $index++) {
    $soak += Publish-Participant -Cli $cli -Url $Url -ApiKey $ApiKey -ApiSecret $ApiSecret -Room $Room -Identity "soak-$index" -Width $VideoWidth -Height $VideoHeight -Seconds $SoakSeconds
}
Start-Sleep -Seconds $SoakSeconds
$alive = ($soak | Where-Object { -not $_.HasExited }).Count
$report += "| длительный прогон | живых подключений: $alive / $($Steps[-1]) |" | Out-Host
$report += "| длительный прогон | живых подключений: $alive / $($Steps[-1]) |"
foreach ($process in $soak) {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue }
}

$elapsed = ((Get-Date) - $started).TotalSeconds
$report += ""
$report += "Полная длительность: $([int]$elapsed) c."
$report += "Потери пакетов, скорость передачи, CPU, RAM и сетевую нагрузку снимайте параллельно"
$report += "статистикой LiveKit (lk room list/порта мониторинга Prometheus) и средствами ОС;"
$report += "итоговое число подключений сверяйте с фактическим выводом установленной версии CLI."
$report | Out-File -FilePath $ReportPath -Encoding utf8
"Отчёт: $ReportPath" | Out-Host
