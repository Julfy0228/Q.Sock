# Нагрузочное испытание SFU LiveKit официальным CLI: lk perf load-test.
# Документация: https://docs.livekit.io/reference/developer-tools/livekit-cli/perf/
#
# Запуск (PowerShell, из корня Q.Sock):
#   .\Tests\Load\load_livekit.ps1 -Url http://127.0.0.1:7880 -ApiKey devkey -ApiSecret <секрет>
#   .\Tests\Load\load_livekit.ps1 -Url wss://media.example.test -ApiKey devkey -ApiSecret <секрет> -Steps 5,15,30 -SoakSeconds 3600
#
# Ступени по ТЗ: 5, 15 и 30 участников, затем длительный профиль (по умолчанию 3600 c).
# Профиль ступени: P публикующих (камера+звук; при заданных --video-publishers и
# --audio-publishers первые участники CLI публикуют ОБА типа дорожек — семантика
# проверена по lk perf load-test --help и документации) и (N-P) подписчиков:
#   5  = 2 публикующих + 3 подписчика
#   15 = 4 публикующих + 11 подписчиков
#   30 = 4 публикующих + 26 подписчиков (профиль ТЗ: 4 камеры + слушатели)
#
# ЧЕСТНЫЕ ОГРАНИЧЕНИЯ CLI (не скрываются):
#   - CLI публикует стандартное разрешение --video-resolution (high=720p), а не
#     640x360@15 из ТЗ; настраиваемый FPS/разрешение и источник демонстрации
#     экрана CLI не поддерживает. Настоящая проверка демонстрации — MediaLoad.
#   - Это АВТОНОМНЫЙ бенчмарк SFU. Он НЕ доказывает непрерывную работу всей
#     системы Q.Sock: часовая совместная проверка — ApiLoad и MediaLoad
#     одновременно на одном контрольном стенде (50 пользователей, 30 в занятии).
#   - Имя комнаты не начинается с "qsock-": LiveKitPolicyReconciler Q.Sock
#     удаляет посторонние подключения в своих комнатах.
#
# Ключи передаются переменными окружения процесса (LIVEKIT_*), не печатаются.
# Состав комнаты сверяется командой lk room list --json во время ступени.
# CLI печатает итоговые таблицы статистики (битрейт, потери пакетов, ошибки)
# прямо в консоль — они сохраняются и в сырой лог. HTML не генерируется.

param(
    [Parameter(Mandatory = $true)][string] $Url,
    [Parameter(Mandatory = $true)][string] $ApiKey,
    [Parameter(Mandatory = $true)][string] $ApiSecret,
    [string] $Room = "benchmark-course-$([DateTime]::UtcNow.ToString('yyyyMMddHHmmss'))",
    [int[]] $Steps = @(5, 15, 30),
    [int] $StepSeconds = 300,
    [int] $SoakSeconds = 3600,
    [int] $MaxPublishers = 4,
    [int] $JoinSecondsBeforeCheck = 30,
    [string] $ResultsDirectory = "artifacts/verification/livekit-load",
    [string] $CliPath = ""
)

$ErrorActionPreference = "Stop"

if ($Room -like "qsock-*") {
    throw "Имя комнаты '$Room' начинается с qsock-: LiveKitPolicyReconciler Q.Sock может удалить нагрузочные подключения. Используйте имя без префикса."
}

function Find-Cli {
    if ($CliPath -ne "" -and (Test-Path $CliPath)) { return (Resolve-Path $CliPath).Path }
    foreach ($name in @("lk", "lk.exe", "livekit-cli", "livekit-cli.exe")) {
        $command = Get-Command $name -ErrorAction SilentlyContinue
        if ($command) { return $command.Source }
    }
    throw "LiveKit CLI не найден. Установите его (https://docs.livekit.io/reference/developer-tools/livekit-cli/) или передайте -CliPath <путь к lk>."
}

function New-LkProcess {
    param([string[]] $Arguments)
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = $script:cli
    # Arguments-строка совместима и с Windows PowerShell 5.1, и с PowerShell 7.
    $quoted = $Arguments | ForEach-Object {
        if ($_ -match "[\s`"]") { '"' + ($_ -replace '"', '"') + '"' } else { $_ }
    }
    $start.Arguments = ($quoted -join " ")
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.CreateNoWindow = $true
    # Секреты — только в окружение дочернего процесса (не в командную строку).
    $start.EnvironmentVariables["LIVEKIT_URL"] = $Url
    $start.EnvironmentVariables["LIVEKIT_API_KEY"] = $ApiKey
    $start.EnvironmentVariables["LIVEKIT_API_SECRET"] = $ApiSecret
    # lk 3.x: для самостоятельного сервера авторизация по API-ключу требует legacy-режима.
    $start.EnvironmentVariables["LIVEKIT_LEGACY_AUTH"] = "1"
    return $start
}

# Запуск lk с потоковой печатью в консоль и в журнал; возврат кода и строк вывода.
function Invoke-Lk {
    param([string[]] $Arguments, [string] $LogPath, [bool] $Quiet = $false)
    $start = New-LkProcess -Arguments $Arguments
    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $start
    [void] $process.Start()
    $log = New-Object System.IO.StreamWriter($LogPath, $false, [System.Text.Encoding]::UTF8)
    $exitCode = -1
    # Состояние захватывается замыканием на процесс (не общее между вызовами).
    $state = [hashtable]::Synchronized(@{ Lines = New-Object System.Collections.Generic.List[string] })
    $show = -not $Quiet
    $handler = [System.Diagnostics.DataReceivedEventHandler] {
        param($sender, $eventArgs)
        if ($eventArgs.Data) {
            if ($show) { Write-Host $eventArgs.Data }
            [void] $state.Lines.Add($eventArgs.Data)
        }
    }.GetNewClosure()
    try {
        # Асинхронное чтение обоих потоков не блокирует каналы вывода.
        $process.add_OutputDataReceived($handler)
        $process.add_ErrorDataReceived($handler)
        $process.BeginOutputReadLine()
        $process.BeginErrorReadLine()
        $process.WaitForExit()
        $exitCode = $process.ExitCode
        foreach ($line in $state.Lines) { $log.WriteLine($line) }
    }
    finally {
        $log.Close()
        $process.Dispose()
    }
    return @{ ExitCode = $exitCode; Lines = $state.Lines }
}

$script:cli = Find-Cli
Write-Host "LiveKit CLI: $script:cli"
$version = Invoke-Lk -Arguments @("--version") -LogPath "$ResultsDirectory/lk-version.log" -Quiet $true
Write-Host ("lk --version: " + ($version.Lines -join " "))
$help = Invoke-Lk -Arguments @("perf", "load-test", "--help") -LogPath "$ResultsDirectory/lk-load-test-help.log" -Quiet $true
if ($help.ExitCode -ne 0) {
    throw "lk perf load-test недоступен в установленной версии CLI (код $($help.ExitCode)). Обновите LiveKit CLI."
}
Write-Host "lk perf load-test доступен; параметры сверены по --help."

New-Item -ItemType Directory -Force -Path $ResultsDirectory | Out-Null
$summary = New-Object System.Collections.Generic.List[object]

function Run-Profile {
    param([string] $Label, [int] $Publishers, [int] $Subscribers, [int] $DurationSeconds)
    Write-Host ""
    Write-Host "=== $Label : $Publishers публикующих (камера+звук) + $Subscribers подписчиков, $DurationSeconds c ==="
    $arguments = @(
        "perf", "load-test",
        "--room", $Room,
        "--video-publishers", "$Publishers",
        "--audio-publishers", "$Publishers",
        "--subscribers", "$Subscribers",
        "--duration", "$($DurationSeconds)s"
    )
    $logPath = Join-Path $ResultsDirectory "$Label.raw.log"
    $start = New-LkProcess -Arguments $arguments
    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $start
    [void] $process.Start()
    $log = New-Object System.IO.StreamWriter($logPath, $false, [System.Text.Encoding]::UTF8)
    $state = [hashtable]::Synchronized(@{ Lines = New-Object System.Collections.Generic.List[string] })
    $handler = [System.Diagnostics.DataReceivedEventHandler] {
        param($sender, $eventArgs)
        if ($eventArgs.Data) {
            Write-Host $eventArgs.Data
            [void] $state.Lines.Add($eventArgs.Data)
        }
    }.GetNewClosure()
    $process.add_OutputDataReceived($handler)
    $process.add_ErrorDataReceived($handler)
    $process.BeginOutputReadLine()
    $process.BeginErrorReadLine()
    $observed = $null
    $exitCode = -1
    try {
        # Даём участникам подключиться, затем сверяем фактический состав комнаты.
        Start-Sleep -Seconds $JoinSecondsBeforeCheck
        $list = Invoke-Lk -Arguments @("room", "list", "--json") -LogPath (Join-Path $ResultsDirectory "$Label.rooms.log") -Quiet $true
        foreach ($line in $list.Lines) {
            $trimmed = $line.Trim()
            if ($trimmed.StartsWith("{") -or $trimmed.StartsWith("""rooms""")) {
                try {
                    $document = $trimmed | ConvertFrom-Json
                    foreach ($candidate in @($document.rooms)) {
                        if ($candidate.name -eq $Room) { $observed = $candidate.numParticipants }
                    }
                } catch { }
            }
        }
        $expected = $Publishers + $Subscribers
        if ($null -ne $observed) {
            Write-Host "Состав комнаты по lk room list во время ступени: $observed участников (ожидалось $expected)."
        } else {
            Write-Host "Состав комнаты не определён через lk room list в момент проверки (записи ниже — сырой вывод)."
        }
        $process.WaitForExit()
        $exitCode = $process.ExitCode
    }
    finally {
        foreach ($line in $state.Lines) { $log.WriteLine($line) }
        $log.Close()
        if (-not $process.HasExited) { $process.Kill() }
        $process.Dispose()
    }
    $passed = ($observed -eq ($Publishers + $Subscribers)) -and ($exitCode -eq 0)
    $summary.Add([pscustomobject]@{
        profile = $Label; publishers = $Publishers; subscribers = $Subscribers
        durationSeconds = $DurationSeconds; observedParticipants = $observed
        exitCode = $exitCode; passed = $passed; log = $logPath
    })
    Write-Host ("ИТОГ {0}: {1}" -f $Label, $(if ($passed) { "PASS" } else { "НЕ ПРОЙДЕНО" }))
}

foreach ($step in $Steps) {
    $publishers = [Math]::Min($MaxPublishers, $step - 1)
    $subscribers = $step - $publishers
    Run-Profile -Label "step-$step" -Publishers $publishers -Subscribers $subscribers -DurationSeconds $StepSeconds
}

# Длительный профиль по ТЗ (по умолчанию 3600 c) при максимальной ступени.
$final = $Steps[-1]
$publishers = [Math]::Min($MaxPublishers, $final - 1)
$subscribers = $final - $publishers
Run-Profile -Label "soak-$final" -Publishers $publishers -Subscribers $subscribers -DurationSeconds $SoakSeconds

# Сводка — таблицей прямо в консоль; без Out-Host в массиве, без HTML.
Write-Host ""
Write-Host "================ СВОДКА НАГРУЗКИ SFU ================"
$summary | Format-Table profile, publishers, subscribers, durationSeconds, observedParticipants, exitCode, passed -AutoSize
$summary | ConvertTo-Json | Out-File (Join-Path $ResultsDirectory "summary.json") -Encoding utf8
Write-Host "Сырые логи и summary.json: $ResultsDirectory"
Write-Host "ПРИМЕЧАНИЕ: это автономный бенчмарк SFU (разрешение high=720p, без демонстрации экрана)."
Write-Host "Часовая проверка всей системы Q.Sock — одновременные ApiLoad и MediaLoad на одном стенде."
if ($summary | Where-Object { -not $_.passed }) { exit 1 }
exit 0
