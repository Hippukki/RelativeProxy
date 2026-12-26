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

. "$PSScriptRoot/Engine.ps1"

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

# Используем явный список файлов, чтобы в архив не попали локальные настройки и профили.
$dependencies = Get-Content -LiteralPath "$PSScriptRoot/runtime-files.txt"
foreach ($file in @('RelativeProxy.exe', 'RelativeProxy.exe.config', 'zxing.dll') + $dependencies) {
    if ($file -notmatch '^[A-Za-z0-9.]+$') { throw 'Unexpected runtime file name' }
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
Copy-Item -LiteralPath "$repository/shared/catalog/V2Fly-LICENSE.txt" -Destination "$portable/licenses"
Copy-Item -LiteralPath "$desktop/engine/LICENSE", "$desktop/engine/README.md" -Destination "$portable/engine"

$engine = "$portable/engine/sing-box.exe"
Copy-VerifiedEngine -Source "$desktop/engine/sing-box.exe" -Destination $engine -WorkDirectory $stage

# Проверяем именно собранный комплект и его библиотеки. В этом режиме адаптер и WFP не создаются.
$verification = Start-Process -FilePath "$portable/RelativeProxy.exe" -ArgumentList '--verify-package' `
    -PassThru -WindowStyle Hidden
if (!$verification.WaitForExit(60000)) {
    $verification.Kill()
    throw 'Packaged client verification timed out'
}
if ($verification.ExitCode -ne 0) { throw 'Packaged client configuration check failed' }

python "$desktop/tests/split_loopback.py" $engine
if ($LASTEXITCODE -ne 0) { throw 'Split routing check failed' }
python "$desktop/tests/managed_loopback.py" $engine
if ($LASTEXITCODE -ne 0) { throw 'Managed routing check failed' }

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
