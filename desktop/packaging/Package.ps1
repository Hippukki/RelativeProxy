# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

<#
.SYNOPSIS
Собрать переносимый архив и установщик Windows после сборки Release.
.DESCRIPTION
Запускать в PowerShell 7. Перед упаковкой проверяются контрольные суммы и раздельная маршрутизация.
.PARAMETER PortableOnly
Подготовить ZIP без запуска компилятора Inno Setup.
#>
[CmdletBinding()]
param([switch]$PortableOnly)

$ErrorActionPreference = 'Stop'
$desktop = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$output = Join-Path $desktop 'build/packages'
$stage = Join-Path $desktop ("build/staging/" + [Guid]::NewGuid().ToString('N'))
$app = Join-Path $desktop 'bin/Release/net48'
$bridge = Join-Path $desktop 'bridge/bin/Release/net48'
$version = [Reflection.AssemblyName]::GetAssemblyName("$app/RelativeProxy.exe").Version.ToString(3)
$name = "RelativeProxyDesktop-$version-win-x64"
$portable = Join-Path $stage $name
$null = New-Item -ItemType Directory -Force -Path $portable, "$portable/bridge", "$portable/engine", $output

<#
.SYNOPSIS
Сверить контрольную сумму файла с ожидаемой.
.PARAMETER Path
Путь к файлу дистрибутива.
.PARAMETER Expected
Ожидаемая сумма SHA-256 в шестнадцатеричном виде.
#>
function Assert-FileHash([string]$Path, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) {
        throw "Unexpected SHA-256 for $Path"
    }
}

<#
.SYNOPSIS
Записать контрольные суммы в порядке имён файлов.
.PARAMETER Root
Папка, относительно которой указываются пути в списке.
.PARAMETER Files
Полные пути проверяемых файлов.
#>
function Write-Checksums([string]$Root, [string[]]$Files) {
    $sums = foreach ($path in ($Files | Sort-Object)) {
        $digest = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        $relative = [IO.Path]::GetRelativePath($Root, $path).Replace('\', '/')
        "$digest  $relative"
    }
    [IO.File]::WriteAllLines((Join-Path $Root 'SHA256SUMS.txt'), [string[]]$sums)
}

<#
.SYNOPSIS
Подготовить проверенный экземпляр sing-box для включения в дистрибутив.
.PARAMETER Source
Путь к локальной копии ядра. При её отсутствии используется архив выпуска.
.PARAMETER Destination
Целевой путь к sing-box.exe в переносимой сборке.
.PARAMETER WorkDirectory
Каталог временных файлов сборки.
#>
function Copy-VerifiedEngine([string]$Source, [string]$Destination, [string]$WorkDirectory) {
    if (Test-Path -LiteralPath $Source) {
        Copy-Item -LiteralPath $Source -Destination $Destination
    } else {
        $archive = Join-Path $WorkDirectory 'sing-box.zip'
        $release = 'sing-box-1.14.10-windows-amd64'
        Invoke-WebRequest "https://github.com/SagerNet/sing-box/releases/download/v1.14.10/$release.zip" -OutFile $archive
        Assert-FileHash $archive 'd7511909646e200c4e37ca518755d9c111d890eb41db7314e88c92c5f8005a77'
        $zip = [IO.Compression.ZipFile]::OpenRead($archive)
        try {
            $entry = $zip.GetEntry("$release/sing-box.exe")
            if (!$entry) { throw 'sing-box.exe missing from verified release archive' }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $Destination)
        } finally { $zip.Dispose() }
    }
    Assert-FileHash $Destination '60b7336156e510111d69ebe58a82d3cef4f96450ee1c4aa65927bd2c4bf4f663'
}

# Используем явный список файлов, чтобы в архив не попали локальные настройки и профили.
foreach ($file in 'RelativeProxy.exe', 'RelativeProxy.exe.config', 'zxing.dll') {
    Copy-Item -LiteralPath "$app/$file" -Destination $portable
}
Assert-FileHash "$portable/zxing.dll" '52f00a43f9574a411009899a6236f3efb5b597fbae0f3163dfec9cbb0c1f4d38'
foreach ($file in 'RelativeProxy.RegionHost.exe', 'RelativeProxy.RegionHost.exe.config') {
    Copy-Item -LiteralPath "$bridge/$file" -Destination "$portable/bridge"
}
Copy-Item -LiteralPath "$desktop/bridge/host.json" -Destination "$portable/bridge"
foreach ($file in 'CheckFiles.cmd', 'CheckGuard.cmd', 'RestoreNetwork.cmd', 'README.md', 'THIRD_PARTY.txt') {
    Copy-Item -LiteralPath "$desktop/$file" -Destination $portable
}
foreach ($directory in 'licenses', 'docs', 'extension') {
    Copy-Item -LiteralPath "$desktop/$directory" -Recurse -Destination $portable
}
# Папка расширения также распространяется отдельно от Desktop.
$repository = Split-Path -Parent $desktop
foreach ($destination in $portable, "$portable/extension") {
    Copy-Item -LiteralPath "$repository/LICENSE", "$repository/NOTICE.txt" -Destination $destination
}
Copy-Item -LiteralPath "$desktop/engine/LICENSE", "$desktop/engine/README.md" -Destination "$portable/engine"

$engine = "$portable/engine/sing-box.exe"
Copy-VerifiedEngine -Source "$desktop/engine/sing-box.exe" -Destination $engine -WorkDirectory $stage

python "$desktop/tests/split_loopback.py" $engine
if ($LASTEXITCODE -ne 0) { throw 'Split routing check failed' }

$files = (Get-ChildItem -LiteralPath $portable -Recurse -File).FullName
if ($files -match '\.(p12|pfx|jks|keystore|key|pem|log|user|suo|idsig|env)$') {
    throw 'Unexpected local files in package'
}
Write-Checksums $portable $files
$archive = "$stage/$name.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($portable, $archive, [IO.Compression.CompressionLevel]::Optimal, $true)
$artifacts = @($archive)

if (!$PortableOnly) {
    $compiler = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6/ISCC.exe'
    if (!(Test-Path -LiteralPath $compiler)) { $compiler = (Get-Command ISCC.exe).Source }
    & $compiler '/Qp' "/DAppVersion=$version" "/DPackageRoot=$portable" "/O$stage" "$PSScriptRoot/Desktop.iss"
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
    $artifacts += "$stage/$name-Setup.exe"
}

Write-Checksums $stage $artifacts
foreach ($file in $artifacts + "$stage/SHA256SUMS.txt") {
    Copy-Item -LiteralPath $file -Destination $output
}
if ($env:GITHUB_OUTPUT) {
    "extension=$portable/extension" >> $env:GITHUB_OUTPUT
}
Write-Output "Windows packages: $output"
