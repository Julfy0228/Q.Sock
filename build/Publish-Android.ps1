param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^v\d{1,4}\.\d{1,3}\.\d{1,3}(-[0-9A-Za-z.-]+)?$')]
    [string]$Version,
    [Parameter(Mandatory = $true)]
    [ValidateSet('android-arm64', 'android-x64', 'android-x86')]
    [string]$Runtime,
    [Parameter(Mandatory = $true)]
    [string]$OutputDirectory,
    [string]$Dotnet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
foreach ($name in 'QSOCK_ANDROID_KEYSTORE', 'QSOCK_ANDROID_PASSWORD', 'QSOCK_ANDROID_CERT_SHA256') {
    if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
        throw "Для подписи APK требуется $name."
    }
}
if ($env:QSOCK_ANDROID_CERT_SHA256 -notmatch '^[a-fA-F0-9]{64}$') {
    throw 'QSOCK_ANDROID_CERT_SHA256 должен содержать SHA-256 сертификата в HEX без разделителей.'
}
$keystore = (Get-Item -LiteralPath $env:QSOCK_ANDROID_KEYSTORE).FullName
$sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { $env:ANDROID_SDK_ROOT }
if (-not $sdk) { throw 'Укажи ANDROID_HOME с установленным Android SDK.' }
$signerName = if ($env:OS -eq 'Windows_NT') { 'apksigner.bat' } else { 'apksigner' }
$signer = Join-Path $sdk "build-tools/36.0.0/$signerName"
if (-not (Test-Path -LiteralPath $signer -PathType Leaf)) {
    throw 'Установи Android SDK Build Tools 36.0.0.'
}

$versionName = $Version.Substring(1)
$components = ($versionName.Split('-')[0]).Split('.')
$versionCode = [long]$components[0] * 1000000 + [long]$components[1] * 1000 + [long]$components[2]
if ($versionCode -lt 1 -or $versionCode -gt 2100000000) { throw 'Версия не помещается в Android versionCode.' }

$project = Join-Path (Split-Path $PSScriptRoot -Parent) 'Q.Sock.Android/Q.Sock.Android.csproj'
$publishDirectory = Join-Path $OutputDirectory ("android-build-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null
$arguments = @(
    'publish', $project, '-c', 'Release', '-f', 'net10.0-android', '-o', $publishDirectory, '-m:1', '-nr:false',
    "-p:QsockAndroidRid=$Runtime", "-p:ApplicationVersion=$versionCode", "-p:ApplicationDisplayVersion=$versionName",
    '-p:AndroidPackageFormats=apk', '-p:AndroidKeyStore=true', "-p:AndroidSigningKeyStore=$keystore",
    '-p:AndroidSigningKeyAlias=qsock', '-p:AndroidSigningStorePass=env:QSOCK_ANDROID_PASSWORD',
    '-p:AndroidSigningKeyPass=env:QSOCK_ANDROID_PASSWORD'
)
& $Dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw "Сборка APK завершилась с кодом $LASTEXITCODE." }

$apk = @(Get-ChildItem -LiteralPath $publishDirectory -Filter '*-Signed.apk' -File)
if ($apk.Count -ne 1) { throw "Ожидался один подписанный APK для $Runtime." }
$verification = @(& $signer verify --print-certs $apk[0].FullName)
if ($LASTEXITCODE -ne 0) { throw "Проверка подписи APK не прошла для $Runtime." }
$digests = @($verification | Select-String '^Signer #\d+ certificate SHA-256 digest: ([a-fA-F0-9]{64})$')
if ($digests.Count -ne 1 -or $digests[0].Matches[0].Groups[1].Value -ne $env:QSOCK_ANDROID_CERT_SHA256) {
    throw "Сертификат APK для $Runtime отличается от ожидаемого."
}
Copy-Item -LiteralPath $apk[0].FullName -Destination (Join-Path $OutputDirectory "Q.Sock-Android-$Runtime.apk")
