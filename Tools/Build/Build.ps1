#Requires -Version 7.2

[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'linux-x64', 'moodle')]
    [string[]]$Target = @('win-x64', 'linux-x64', 'moodle'),
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$OutputDirectory,
    [switch]$NoTests
)

$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repository 'artifacts/release'
}
$OutputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$stage = Join-Path ([IO.Path]::GetTempPath()) ('qsock-build-' + [guid]::NewGuid().ToString('N'))
$buildArtifacts = Join-Path $stage 'build'
$packages = Join-Path $stage 'packages'

function Invoke-Dotnet {
    param([string[]]$Arguments)

    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments[0]) завершился с кодом $LASTEXITCODE."
    }
}

try {
    [IO.Directory]::CreateDirectory($packages) | Out-Null
    if (-not $NoTests -and ($Target -contains 'win-x64' -or $Target -contains 'linux-x64')) {
        Invoke-Dotnet -Arguments @(
            'test', (Join-Path $repository 'Q.Sock.Server.Tests/Q.Sock.Server.Tests.csproj'), '-c', $Configuration,
            '--artifacts-path', $buildArtifacts, '--disable-build-servers'
        )
    }
    if (-not $NoTests -and $Target -contains 'moodle') {
        Invoke-Dotnet -Arguments @(
            'test', (Join-Path $repository 'Q.Sock.Plugins.Moodle.Tests/Q.Sock.Plugins.Moodle.Tests.csproj'),
            '-c', $Configuration, '--artifacts-path', $buildArtifacts, '--disable-build-servers'
        )
    }

    foreach ($platform in ($Target | Select-Object -Unique)) {
        $layout = Join-Path $stage $platform
        [IO.Directory]::CreateDirectory($layout) | Out-Null
        if ($platform -eq 'moodle') {
            $pluginOutput = Join-Path $stage 'plugin-output'
            Invoke-Dotnet -Arguments @(
                'build', (Join-Path $repository 'Q.Sock.Plugins.Moodle/Q.Sock.Plugins.Moodle.csproj'),
                '-c', $Configuration, '--artifacts-path', $buildArtifacts, '--disable-build-servers', '-o', $pluginOutput
            )
            Copy-Item -LiteralPath (Join-Path $pluginOutput 'Q.Sock.Plugins.Moodle.dll') -Destination $layout

            foreach ($type in @('local', 'mod')) {
                $plugin = Join-Path $repository "integrations/moodle/$type/qsock"
                if (-not (Test-Path -LiteralPath (Join-Path $plugin 'version.php') -PathType Leaf)) {
                    throw "Файл version.php плагина $type`_qsock отсутствует."
                }
                [IO.Compression.ZipFile]::CreateFromDirectory(
                    $plugin, (Join-Path $layout "${type}_qsock.zip"),
                    [IO.Compression.CompressionLevel]::Optimal, $true
                )
            }
            $archive = 'qsock-moodle.zip'
        }
        else {
            Invoke-Dotnet -Arguments @(
                'publish', (Join-Path $repository 'Q.Sock.Server/Q.Sock.Server.csproj'),
                '-c', $Configuration, '-r', $platform, '--self-contained', 'true',
                '--artifacts-path', $buildArtifacts, '--disable-build-servers',
                '-o', (Join-Path $layout 'server')
            )
            $installer = if ($platform -eq 'win-x64') { 'install.ps1' } else { 'install.sh' }
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot $installer) -Destination $layout
            Copy-Item -LiteralPath (Join-Path $repository 'LICENSE.txt') -Destination $layout
            $archive = "qsock-server-$platform.zip"
        }
        [IO.Compression.ZipFile]::CreateFromDirectory((Resolve-Path -LiteralPath $layout).Path, (Join-Path $packages $archive))
    }

    [IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
    Get-ChildItem -LiteralPath $packages -Filter '*.zip' | ForEach-Object {
        $destination = Join-Path $OutputDirectory $_.Name
        $temporaryArchive = Join-Path $OutputDirectory ('.' + $_.Name + '.' + [guid]::NewGuid().ToString('N'))
        try {
            Copy-Item -LiteralPath $_.FullName -Destination $temporaryArchive
            [IO.File]::Move($temporaryArchive, $destination, $true)
        }
        finally {
            if (Test-Path -LiteralPath $temporaryArchive) {
                Remove-Item -LiteralPath $temporaryArchive
            }
        }
        Get-Item -LiteralPath $destination
    }
}
finally {
    if (Test-Path -LiteralPath $stage -PathType Container) {
        $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
        if ($resolvedStage -eq $stage) {
            Remove-Item -LiteralPath $resolvedStage -Recurse -Force
        }
    }
}
