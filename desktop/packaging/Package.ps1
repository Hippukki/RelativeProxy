# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

<#
.SYNOPSIS
Опубликовать автономные клиент и мост .NET 10, собрать ZIP и установщик Windows.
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
$version = ([xml](Get-Content "$desktop/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid desktop version' }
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

# Публикуем в новый каталог. Содержимое bin, старые версии и локальные профили не копируются.
$options = @('-c', 'Release', '--self-contained', 'true', '-p:DebugType=None', '-p:RestoreLockedMode=true')
dotnet publish "$desktop/src/Desktop/RelativeProxy.Desktop.csproj" @options -o $portable
if ($LASTEXITCODE) { throw 'WPF publish failed' }
dotnet publish "$desktop/bridge/RegionHost.csproj" @options -o "$portable/bridge"
if ($LASTEXITCODE) { throw 'Chrome bridge publish failed' }
if ([Reflection.AssemblyName]::GetAssemblyName("$portable/RelativeProxy.dll").Version.ToString(3) -ne $version) {
    throw 'Version mismatch between the application and installer'
}
dotnet build "$desktop/tests/RelativeProxy.Tests.csproj" -c Release -p:RestoreLockedMode=true
if ($LASTEXITCODE) { throw 'Test runner build failed' }
Copy-Item -LiteralPath "$desktop/bridge/host.json" -Destination "$portable/bridge"
foreach ($file in 'CheckFiles.cmd', 'CheckGuard.cmd', 'RestoreNetwork.cmd', 'README.md', 'THIRD_PARTY.txt') {
    Copy-Item -LiteralPath "$desktop/$file" -Destination $portable
}
# Вспомогательные файлы берём по списку Git, исключая локальные выгрузки и снимки.
$assets = git -C $desktop ls-files -- licenses docs extension
if ($LASTEXITCODE -or !$assets) { throw 'Cannot enumerate tracked desktop assets' }
foreach ($file in $assets) {
    $target = Join-Path $portable $file
    [IO.Directory]::CreateDirectory((Split-Path -Parent $target)) | Out-Null
    Copy-Item -LiteralPath (Join-Path $desktop $file) -Destination $target
}

# Версии лицензий совпадают с фактически включёнными средой и библиотеками.
$packages = dotnet msbuild "$desktop/src/Desktop/RelativeProxy.Desktop.csproj" -getProperty:NuGetPackageRoot
if ($LASTEXITCODE -or !$packages) { throw 'Cannot find restored NuGet packages' }
$runtime = (Get-Content "$portable/RelativeProxy.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
$coreVersion = ($runtime | Where-Object name -eq 'Microsoft.NETCore.App').version
$wpfVersion = ($runtime | Where-Object name -eq 'Microsoft.WindowsDesktop.App').version
if (!$coreVersion -or !$wpfVersion) { throw 'The Windows package must include the desktop runtime' }
$lock = Get-Content "$desktop/src/Desktop/packages.lock.json" -Raw | ConvertFrom-Json
$toolkit = ($lock.dependencies.PSObject.Properties.Value.'CommunityToolkit.Mvvm'.resolved | Select-Object -First 1)
Copy-Item -LiteralPath "$packages/communitytoolkit.mvvm/$toolkit/License.md" -Destination "$portable/licenses/CommunityToolkit.Mvvm.md"
Copy-Item -LiteralPath "$packages/communitytoolkit.mvvm/$toolkit/ThirdPartyNotices.txt" -Destination "$portable/licenses/CommunityToolkit.Notices.txt"
Copy-Item -LiteralPath "$packages/microsoft.windowsdesktop.app.runtime.win-x64/$wpfVersion/LICENSE" -Destination "$portable/licenses/WindowsDesktop.txt"
Copy-Item -LiteralPath "$packages/microsoft.netcore.app.runtime.win-x64/$coreVersion/THIRD-PARTY-NOTICES.TXT" -Destination "$portable/licenses/Dotnet.Notices.txt"
# Папка расширения также распространяется отдельно от Desktop.
$repository = Split-Path -Parent $desktop
foreach ($destination in $portable, "$portable/extension") {
    Copy-Item -LiteralPath "$repository/LICENSE", "$repository/NOTICE.txt" -Destination $destination
}
Copy-Item -LiteralPath "$repository/shared/catalog/V2Fly-LICENSE.txt" -Destination "$portable/licenses"
Copy-Item -LiteralPath "$desktop/licenses/Lucide.txt" -Destination "$portable/extension"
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

# Точка входа Chrome обязана запускаться автономно и отвергать посторонний источник до чтения реестра.
& "$portable/bridge/RelativeProxy.RegionHost.exe" '--verify-package'
if ($LASTEXITCODE -ne 2) { throw 'Packaged Chrome bridge did not reject an unknown origin' }

python "$desktop/tests/split_loopback.py" $engine
if ($LASTEXITCODE -ne 0) { throw 'Split routing check failed' }
python "$desktop/tests/managed_loopback.py" $engine
if ($LASTEXITCODE -ne 0) { throw 'Managed routing check failed' }

$files = (Get-ChildItem -LiteralPath $portable -Recurse -File).FullName
if ($files -match '\.(p12|pfx|jks|keystore|key|pem|log|user|suo|idsig|env|dpapi|pass|pdb)$') {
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
