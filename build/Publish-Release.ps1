param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^v\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string]$Version,
    [string]$Dotnet = 'dotnet',
    [switch]$Upload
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
        [string]$Name
    )

    if (-not (Test-Path -LiteralPath $SourceDirectory -PathType Container)) {
        throw "Не найдена папка сборки: $SourceDirectory"
    }

    $destination = Join-Path $stagedAssets $Name
    if (Test-Path -LiteralPath $destination) {
        throw "Архив уже существует: $destination"
    }

    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $SourceDirectory,
        $destination,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false
    )
    Write-Host "Создан $Name"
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

$expectedArchiveCount = 14
$existingReleaseFiles = @()
$resumeUpload = $false
if (Test-Path -LiteralPath $releaseDirectory) {
    $existingReleaseFiles = @(Get-ChildItem -LiteralPath $releaseDirectory -Filter '*.zip' -File)
    if ($Upload -and $existingReleaseFiles.Count -eq $expectedArchiveCount) {
        $resumeUpload = $true
    }
    else {
        throw "Папка релиза уже существует: $releaseDirectory. Удали незавершённую папку или укажи новую версию."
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
        Write-Host "Возобновляю загрузку готовых архивов из $releaseDirectory" -ForegroundColor Cyan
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
        Invoke-Checked -File 'gh' -Arguments $arguments -Description "Загрузка ZIP-архивов в GitHub Release $Version"
        if ($draftState -eq 'true') {
            Invoke-Checked -File 'gh' -Arguments @('release', 'edit', $Version, '--repo', $repositorySlug, '--draft=false') -Description "Публикация GitHub Release $Version"
        }
        return
    }

    Invoke-Checked -File $Dotnet -Arguments @('--version') -Description 'Проверка .NET SDK'

    & (Join-Path $PSScriptRoot 'Build-Browser.ps1') -Dotnet $Dotnet -Configuration Release -Publish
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

    foreach ($runtime in @('android-arm64', 'android-x64', 'android-x86')) {
        Invoke-Checked -File $Dotnet -Arguments @(
            'publish', $androidProject, '-c', 'Debug', '-f', 'net10.0-android',
            "-p:QsockAndroidRid=$runtime", '-m:1', '-nr:false'
        ) -Description "Сборка тестового APK для $runtime"

        $apk = Get-ChildItem -LiteralPath (Join-Path $repository 'Q.Sock.Android/bin/Debug/net10.0-android') `
            -Filter '*.apk' -File -Recurse |
            Where-Object { $_.FullName -match ("[\\/]" + [regex]::Escape($runtime) + "[\\/]") } |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1
        if ($null -eq $apk) {
            throw "После сборки $runtime не найден APK."
        }

        $androidPackage = Join-Path $workDirectory "android-$runtime"
        New-Item -ItemType Directory -Path $androidPackage -Force | Out-Null
        Copy-Item -LiteralPath $apk.FullName -Destination (Join-Path $androidPackage "Q.Sock-$runtime-debug.apk")
        Set-Content -LiteralPath (Join-Path $androidPackage 'README.txt') -Encoding UTF8 -Value @(
            'Это отладочная сборка Q.Sock, подписанная ключом разработчика.'
            'Для публикации в магазине приложений APK нужно собрать с собственным ключом подписи.'
        )
        Add-Zip -SourceDirectory $androidPackage -Name "Q.Sock-Android-$runtime-debug.zip"
    }

    $moodleOutput = Join-Path $workDirectory 'moodle'
    foreach ($runtime in @('linux-x64', 'linux-arm64', 'win-x64')) {
        & (Join-Path $PSScriptRoot 'Package-Moodle.ps1') `
            -Dotnet $Dotnet -Runtime $runtime -OutputDirectory $moodleOutput -SkipBrowserBuild
        if ($LASTEXITCODE -ne 0) {
            throw "Не удалось собрать Moodle-пакеты для $runtime."
        }
    }
    Get-ChildItem -LiteralPath $moodleOutput -Filter '*.zip' -File | ForEach-Object {
        $destination = Join-Path $stagedAssets $_.Name
        Copy-Item -LiteralPath $_.FullName -Destination $destination
    }

    $stagedFiles = @(Get-ChildItem -LiteralPath $stagedAssets -Filter '*.zip' -File)
    if ($stagedFiles.Count -lt 1) {
        throw 'Не созданы архивы релиза.'
    }

    New-Item -ItemType Directory -Path $releaseDirectory -Force | Out-Null
    foreach ($file in $stagedFiles) {
        $destination = Join-Path $releaseDirectory $file.Name
        Copy-Item -LiteralPath $file.FullName -Destination $destination
        $assets.Add($destination)
    }

    Write-Host "`nПодготовлены ZIP-архивы: $releaseDirectory" -ForegroundColor Green
    Get-ChildItem -LiteralPath $releaseDirectory -Filter '*.zip' -File |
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
        Invoke-Checked -File 'gh' -Arguments $arguments -Description "Загрузка ZIP-архивов в GitHub Release $Version"
        if ($draftState -eq 'true') {
            Invoke-Checked -File 'gh' -Arguments @('release', 'edit', $Version, '--repo', $repositorySlug, '--draft=false') -Description "Публикация GitHub Release $Version"
        }
    }
}
finally {
    if (Test-Path -LiteralPath $workDirectory) {
        $resolvedWork = (Resolve-Path -LiteralPath $workDirectory).Path
        $resolvedRoot = (Resolve-Path -LiteralPath (Join-Path $artifactRoot 'release-work')).Path
        if (-not $resolvedWork.StartsWith($resolvedRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Отказ от удаления временной папки вне artifacts/release-work.'
        }
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
}
