param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^v\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string]$Version,
    [string]$Dotnet = 'dotnet',
    [switch]$Upload,
    [switch]$SkipAndroid,
    [switch]$InProcessWasmTasks
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$repository = Split-Path $PSScriptRoot -Parent
$artifactRoot = Join-Path $repository 'artifacts'
$releaseDirectory = Join-Path $artifactRoot "releases/$Version"
$workDirectory = Join-Path $artifactRoot ('release-work/' + [guid]::NewGuid().ToString('N'))
$stagedAssets = Join-Path $workDirectory 'assets'
$serverProject = Join-Path $repository 'Q.Sock.Server/Q.Sock.Server.csproj'
$clientProject = Join-Path $repository 'Q.Sock.Client/Q.Sock.Client.csproj'
$androidProject = Join-Path $repository 'Q.Sock.Android/Q.Sock.Android.csproj'
$assets = [System.Collections.Generic.List[string]]::new()
$zipJobs = [System.Collections.Generic.List[System.Management.Automation.Job]]::new()
$androidRuntimes = @('android-arm64', 'android-x64', 'android-x86')
$repositorySlug = 'Julfy0228/Q.Sock'

function Invoke-Checked {
    param(
        [string]$File,
        [string[]]$Arguments,
        [string]$Description
    )

    Write-Host "`n== $Description ==" -ForegroundColor Cyan
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Description завершилась с кодом $LASTEXITCODE."
    }
}

function Get-GitHubReleaseDraftState {
    param([string]$Tag)

    $previousPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $output = @(& gh release view $Tag --repo $repositorySlug --json isDraft --jq .isDraft 2>&1)
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }

    if ($exitCode -ne 0 -or $output.Count -eq 0) {
        return $null
    }
    return ([string]$output[-1]).Trim()
}

function Add-Zip {
    param(
        [string]$SourceDirectory,
        [string]$Name,
        [switch]$IncludeBaseDirectory
    )

    if (-not (Test-Path -LiteralPath $SourceDirectory -PathType Container)) {
        throw "Не найдена папка сборки: $SourceDirectory"
    }

    $destination = Join-Path $stagedAssets $Name
    if (Test-Path -LiteralPath $destination) {
        throw "Архив уже существует: $destination"
    }

    $job = Start-Job -Name $Name -ArgumentList $SourceDirectory, $destination, $IncludeBaseDirectory.IsPresent -ScriptBlock {
        param($Source, $Archive, $IncludeDirectory)
        $ErrorActionPreference = 'Stop'
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::CreateFromDirectory(
            $Source, $Archive, [System.IO.Compression.CompressionLevel]::Optimal, $IncludeDirectory
        )
    }
    $zipJobs.Add($job)
    Write-Host "Упаковка в фоне: $Name"
}

function Publish-Server {
    param([string]$Runtime)

    $output = Join-Path $workDirectory "server-$Runtime"
    Invoke-Checked -File $Dotnet -Arguments @(
        'publish', $serverProject, '-c', 'Release', '-r', $Runtime,
        '--self-contained', 'true', '-o', $output, '-m:1', '-nr:false',
        '-p:MSBuildEnableWorkloadResolver=false'
    ) -Description "Публикация сервера для $Runtime"
    Add-Zip -SourceDirectory $output -Name "Q.Sock-Server-$Runtime.zip"
}

if ($SkipAndroid -and $Upload) { throw 'Для загрузки полного релиза нужны подписанные APK.' }
$expectedAssetCount = if ($SkipAndroid) { 11 } else { 14 }
$expectedApks = @($androidRuntimes | ForEach-Object { "Q.Sock-Android-$_.apk" })
$existingReleaseFiles = @()
$resumeUpload = $false
if (Test-Path -LiteralPath $releaseDirectory) {
    $existingReleaseFiles = @(Get-ChildItem -LiteralPath $releaseDirectory -File |
        Where-Object Extension -in '.zip', '.apk')
    $missingApks = @($expectedApks | Where-Object { $_ -notin $existingReleaseFiles.Name })
    if ($Upload -and $existingReleaseFiles.Count -eq $expectedAssetCount -and $missingApks.Count -eq 0) {
        $resumeUpload = $true
    }
    else {
        throw "Папка релиза уже существует: $releaseDirectory. Удали незавершённую папку или укажи новую версию."
    }
}

if (-not $SkipAndroid -and -not $resumeUpload) {
    foreach ($name in 'QSOCK_ANDROID_KEYSTORE', 'QSOCK_ANDROID_PASSWORD', 'QSOCK_ANDROID_CERT_SHA256') {
        if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
            throw "Для выпуска подписанных APK требуется $name."
        }
    }
}

if ($Upload) {
    Invoke-Checked -File 'gh' -Arguments @('auth', 'status') -Description 'Проверка авторизации GitHub CLI'
    if (-not $resumeUpload) {
        $status = @(& git -C $repository status --porcelain)
        if ($status.Count -gt 0) {
            throw 'Перед публикацией закоммить изменения. Рабочая копия должна быть чистой.'
        }

        Invoke-Checked -File 'git' -Arguments @('-C', $repository, 'fetch', 'origin') -Description 'Обновление ссылок GitHub'

        $upstream = (& git -C $repository rev-parse --abbrev-ref --symbolic-full-name '@{u}').Trim()
        if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($upstream)) {
            throw 'Для текущей ветки Git не настроена upstream-ветка.'
        }
        $head = (& git -C $repository rev-parse HEAD).Trim()
        $upstreamHead = (& git -C $repository rev-parse $upstream).Trim()
        if ($head -ne $upstreamHead) {
            throw 'Сначала отправь текущую ветку в GitHub, чтобы релиз ссылался на опубликованный коммит.'
        }

        $localTag = @(& git -C $repository tag --list $Version)
        $remoteTag = @(& git -C $repository ls-remote --tags origin "refs/tags/$Version")
        if ($localTag.Count -gt 0 -or $remoteTag.Count -gt 0) {
            throw "Тег $Version уже существует. Выбери новую версию."
        }
    }
}
New-Item -ItemType Directory -Path (Join-Path $artifactRoot 'release-work') -Force | Out-Null
New-Item -ItemType Directory -Path $workDirectory -Force | Out-Null
New-Item -ItemType Directory -Path $stagedAssets -Force | Out-Null

try {
    if ($resumeUpload) {
        foreach ($file in $existingReleaseFiles) {
            $assets.Add($file.FullName)
        }
        Write-Host "Возобновляю загрузку готовых файлов из $releaseDirectory" -ForegroundColor Cyan
        $head = (& git -C $repository rev-parse HEAD).Trim()
        $draftState = Get-GitHubReleaseDraftState -Tag $Version
        if ($null -eq $draftState) {
            Invoke-Checked -File 'gh' -Arguments @(
                'release', 'create', $Version, '--repo', $repositorySlug,
                '--draft', '--title', "Q.Sock $Version", '--generate-notes', '--target', $head
            ) -Description "Создание черновика GitHub Release $Version"
            for ($attempt = 0; $attempt -lt 10; $attempt++) {
                $draftState = Get-GitHubReleaseDraftState -Tag $Version
                if ($null -ne $draftState) { break }
                Start-Sleep -Seconds 1
            }
        }
        if ($null -eq $draftState) {
            throw "GitHub пока не находит черновик релиза $Version. Повтори команду через несколько секунд."
        }
        $arguments = @('release', 'upload', $Version, '--repo', $repositorySlug) + $assets.ToArray() + @('--clobber')
        Invoke-Checked -File 'gh' -Arguments $arguments -Description "Загрузка файлов в GitHub Release $Version"
        if ($draftState -eq 'true') {
            Invoke-Checked -File 'gh' -Arguments @('release', 'edit', $Version, '--repo', $repositorySlug, '--draft=false') -Description "Публикация GitHub Release $Version"
        }
        return
    }

    Invoke-Checked -File $Dotnet -Arguments @('--version') -Description 'Проверка .NET SDK'

    & (Join-Path $PSScriptRoot 'Build-Browser.ps1') -Dotnet $Dotnet -Configuration Release -Publish -InProcessWasmTasks:$InProcessWasmTasks
    if ($LASTEXITCODE -ne 0) {
        throw 'Не удалось собрать браузерный клиент.'
    }

    $browserAssets = Join-Path $repository 'Q.Sock.Server/wwwroot/avalonia'
    Add-Zip -SourceDirectory $browserAssets -Name 'Q.Sock-Browser-assets.zip'

    foreach ($runtime in @('linux-x64', 'linux-arm64', 'win-x64')) {
        Publish-Server -Runtime $runtime
    }

    $clientOutput = Join-Path $workDirectory 'client-win-x64'
    Invoke-Checked -File $Dotnet -Arguments @(
        'publish', $clientProject, '-c', 'Release', '-r', 'win-x64',
        '--self-contained', 'true', '-o', $clientOutput, '-m:1', '-nr:false',
        '-p:MSBuildEnableWorkloadResolver=false'
    ) -Description 'Публикация настольного клиента для Windows x64'
    Add-Zip -SourceDirectory $clientOutput -Name 'Q.Sock-Desktop-windows-x64.zip'

    if (-not $SkipAndroid) {
        foreach ($runtime in $androidRuntimes) {
            $androidOutput = Join-Path $workDirectory $runtime
            & (Join-Path $PSScriptRoot 'Publish-Android.ps1') -Version $Version -Runtime $runtime -OutputDirectory $androidOutput -Dotnet $Dotnet
            $apkName = "Q.Sock-Android-$runtime.apk"
            Copy-Item -LiteralPath (Join-Path $androidOutput $apkName) -Destination (Join-Path $stagedAssets $apkName)
        }
    }

    foreach ($runtime in @('linux-x64', 'linux-arm64', 'win-x64')) {
        $moodleOutput = Join-Path $workDirectory "moodle-$runtime"
        & (Join-Path $PSScriptRoot 'Package-Moodle.ps1') `
            -Dotnet $Dotnet -Runtime $runtime -OutputDirectory $moodleOutput -SkipBrowserBuild -StageOnly
        if ($LASTEXITCODE -ne 0) {
            throw "Не удалось собрать Moodle-пакеты для $runtime."
        }
        foreach ($type in @('local', 'mod')) {
            Add-Zip -SourceDirectory (Join-Path $moodleOutput "$type/qsock") -Name "${type}_qsock_$runtime.zip" -IncludeBaseDirectory
        }
    }

    foreach ($job in $zipJobs) {
        $null = Wait-Job -Job $job
        Receive-Job -Job $job -ErrorAction Stop
        if ($job.State -ne 'Completed') { throw "Не удалось создать $($job.Name)." }
        Write-Host "Создан $($job.Name)"
    }
    $stagedFiles = @(Get-ChildItem -LiteralPath $stagedAssets -File | Where-Object Extension -in '.zip', '.apk')
    if ($stagedFiles.Count -ne $expectedAssetCount) {
        throw "Ожидалось $expectedAssetCount файлов релиза, получено $($stagedFiles.Count)."
    }

    New-Item -ItemType Directory -Path $releaseDirectory -Force | Out-Null
    foreach ($file in $stagedFiles) {
        $destination = Join-Path $releaseDirectory $file.Name
        Copy-Item -LiteralPath $file.FullName -Destination $destination
        $assets.Add($destination)
    }

    Write-Host "`nПодготовлены файлы релиза: $releaseDirectory" -ForegroundColor Green
    Get-ChildItem -LiteralPath $releaseDirectory -File |
        Where-Object Extension -in '.zip', '.apk' |
        Sort-Object Name |
        Format-Table Name, Length -AutoSize

    if ($Upload) {
        $head = (& git -C $repository rev-parse HEAD).Trim()
        $draftState = Get-GitHubReleaseDraftState -Tag $Version
        if ($null -eq $draftState) {
            Invoke-Checked -File 'gh' -Arguments @(
                'release', 'create', $Version, '--repo', $repositorySlug,
                '--draft', '--title', "Q.Sock $Version", '--generate-notes', '--target', $head
            ) -Description "Создание черновика GitHub Release $Version"
            for ($attempt = 0; $attempt -lt 10; $attempt++) {
                $draftState = Get-GitHubReleaseDraftState -Tag $Version
                if ($null -ne $draftState) { break }
                Start-Sleep -Seconds 1
            }
        }
        if ($null -eq $draftState) {
            throw "GitHub пока не находит черновик релиза $Version. Повтори команду через несколько секунд."
        }
        $arguments = @('release', 'upload', $Version, '--repo', $repositorySlug) + $assets.ToArray() + @('--clobber')
        Invoke-Checked -File 'gh' -Arguments $arguments -Description "Загрузка файлов в GitHub Release $Version"
        if ($draftState -eq 'true') {
            Invoke-Checked -File 'gh' -Arguments @('release', 'edit', $Version, '--repo', $repositorySlug, '--draft=false') -Description "Публикация GitHub Release $Version"
        }
    }
}
finally {
    foreach ($job in $zipJobs) { Remove-Job -Job $job -Force }
    if (Test-Path -LiteralPath $workDirectory) {
        $resolvedWork = (Resolve-Path -LiteralPath $workDirectory).Path
        $resolvedRoot = (Resolve-Path -LiteralPath (Join-Path $artifactRoot 'release-work')).Path
        if (-not $resolvedWork.StartsWith($resolvedRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Отказ от удаления временной папки вне artifacts/release-work.'
        }
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
}
