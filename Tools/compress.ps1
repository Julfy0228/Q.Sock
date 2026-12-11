#Requires -Version 7.2

param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$Path,

    [Parameter(Position = 1)]
    [string]$Output,

    [switch]$Force
)

$ErrorActionPreference = "Stop"

$source = (Resolve-Path -LiteralPath $Path).Path

if (-not $Output) {
    $Output = "$source.br"
}

$destination = $ExecutionContext.SessionState.Path.
    GetUnresolvedProviderPathFromPSPath($Output)

if ($source -eq $destination) {
    throw "Source and destination must be different."
}

if ($Force) {
    $mode = [System.IO.FileMode]::Create
}
else {
    $mode = [System.IO.FileMode]::CreateNew
}

$inputStream = [System.IO.File]::OpenRead($source)

try {
    $outputStream = [System.IO.File]::Open(
        $destination, $mode
    )

    try {
        $compressor = [System.IO.Compression.BrotliStream]::new(
            $outputStream,
            [System.IO.Compression.CompressionLevel]::SmallestSize
        )

        try {
            $inputStream.CopyTo($compressor)
        }
        finally {
            $compressor.Dispose()
        }
    }
    finally {
        $outputStream.Dispose()
    }
}
finally {
    $inputStream.Dispose()
}

$original = (Get-Item -LiteralPath $source).Length
$compressed = (Get-Item -LiteralPath $destination).Length

Write-Host "Source:      $source"
Write-Host "Destination: $destination"
Write-Host "Original:    $original bytes"
Write-Host "Compressed:  $compressed bytes"

if ($original -gt 0) {
    $saved = (1 - $compressed / $original) * 100
    Write-Host "Saved:       $($saved.ToString('F2'))%"
}