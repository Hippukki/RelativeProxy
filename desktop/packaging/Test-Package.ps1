# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

<#
.SYNOPSIS
Сверить переносимый архив и запустить клиент из распакованного каталога.
.PARAMETER Packages
Папка ZIP и контрольных сумм после Package.ps1.
.PARAMETER Install
Дополнительно выполнить установку и удаление на одноразовом агенте Windows.
#>
[CmdletBinding()]
param(
    [string]$Packages = (Join-Path $PSScriptRoot '../build/packages'),
    [switch]$Install
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Packages).Path
$scratch = Join-Path ([IO.Path]::GetTempPath()) ("Relative Proxy checks " + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
. "$PSScriptRoot/Engine.ps1"

<#
.SYNOPSIS
Запустить проверку без интерфейса и ограничить время ожидания.
.PARAMETER File
Проверяемый исполняемый файл.
.PARAMETER Arguments
Аргументы процесса.
.PARAMETER Expected
Ожидаемый код выхода.
#>
function Invoke-PackageCheck([string]$File, [string[]]$Arguments, [int]$Expected = 0) {
    $process = Start-Process -FilePath $File -ArgumentList $Arguments -PassThru -WindowStyle Hidden
    if (!$process.WaitForExit(120000)) {
        $process.Kill()
        throw "Timeout: $File"
    }
    if ($process.ExitCode -ne $Expected) { throw "$File exited with $($process.ExitCode)" }
}

<#
.SYNOPSIS
Проверить формат SHA256SUMS и каждый перечисленный файл в пределах корневой папки.
.PARAMETER Directory
Папка с проверяемыми файлами.
.OUTPUTS
Относительные имена проверенных файлов.
#>
function Test-Manifest([string]$Directory) {
    foreach ($line in Get-Content -LiteralPath "$Directory/SHA256SUMS.txt") {
        if ($line -notmatch '^([0-9a-f]{64})  (.+)$') { throw 'Malformed checksum entry' }
        $relative = $Matches[2]
        $path = [IO.Path]::GetFullPath($relative, $Directory)
        if (!$path.StartsWith($Directory + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid checksum path' }
        Assert-FileHash $path $Matches[1]
        $relative
    }
}

<#
.SYNOPSIS
Проверить файлы и отсутствие зависимости от установленного .NET.
.PARAMETER Directory
Каталог клиента.
#>
function Test-Client([string]$Directory) {
    $files = @(Test-Manifest $Directory)
    foreach ($required in 'RelativeProxy.exe', 'RelativeProxy.dll', 'RelativeProxy.Domain.dll',
        'RelativeProxy.Application.dll', 'RelativeProxy.Infrastructure.dll', 'CommunityToolkit.Mvvm.dll',
        'PresentationFramework.dll', 'coreclr.dll', 'bridge/RelativeProxy.RegionHost.exe', 'bridge/coreclr.dll',
        'engine/sing-box.exe', 'extension/manifest.json', 'licenses/Inter.txt', 'licenses/Lucide.txt',
        'extension/fonts/Inter-Regular.woff2', 'extension/fonts/Inter-Bold.woff2',
        'extension/fonts/Inter.txt', 'extension/Lucide.txt',
        'licenses/CommunityToolkit.Mvvm.md', 'licenses/Dotnet.Notices.txt') {
        if ($files -notcontains $required) { throw "Missing $required" }
    }
    if ($files -match '\.(dpapi|pass|key|log|config|pdb)$') { throw 'Unexpected file in manifest' }
    Invoke-PackageCheck "$Directory/RelativeProxy.exe" @('--verify-package')
    Invoke-PackageCheck "$Directory/bridge/RelativeProxy.RegionHost.exe" @('--verify-package') 2
    Write-Output "Verified $($files.Count) files and both executables in $Directory"
}

<#
.SYNOPSIS
Отправить один кадр Native Messaging и пропустить публикации региона до ответа на запрос.
.PARAMETER Bridge
Запущенный модуль из проверяемой поставки.
.PARAMETER Site
Тестовый домен или ошибочное значение для проверки отказа.
#>
function Invoke-InspectionRequest([Diagnostics.Process]$Bridge, [string]$Site) {
    $request = [Text.Encoding]::UTF8.GetBytes((@{ inspect = $Site } | ConvertTo-Json -Compress))
    $output = $Bridge.StandardInput.BaseStream
    $output.Write([BitConverter]::GetBytes([int]$request.Length), 0, 4)
    $output.Write($request, 0, $request.Length)
    $output.Flush()

    $stream = $Bridge.StandardOutput.BaseStream
    $header = [byte[]]::new(4)
    $timeout = [Threading.CancellationTokenSource]::new(20000)
    try {
        do {
            $null = $stream.ReadExactlyAsync($header, 0, 4, $timeout.Token).AsTask().WaitAsync($timeout.Token).GetAwaiter().GetResult()
            $size = [BitConverter]::ToInt32($header, 0)
            if ($size -le 0 -or $size -gt 49152) { throw 'Unexpected frame length' }
            $data = [byte[]]::new($size)
            $null = $stream.ReadExactlyAsync($data, 0, $size, $timeout.Token).AsTask().WaitAsync($timeout.Token).GetAwaiter().GetResult()
            $reply = [Text.Encoding]::UTF8.GetString($data) | ConvertFrom-Json
        } until ($reply.inspectResult)
        return $reply.inspectResult
    } finally {
        $timeout.Dispose()
    }
}

<#
.SYNOPSIS
Проверить переход из Chrome в установленный WPF без запуска VPN, только на чистом агенте GitHub.
.PARAMETER Directory
Временный каталог только что установленного клиента.
#>
function Test-InstalledBridge([string]$Directory) {
    $key = 'Software\Google\Chrome\NativeMessagingHosts\com.relativeproxy.region'
    $user = [Microsoft.Win32.Registry]::CurrentUser
    $manifest = (Resolve-Path -LiteralPath "$Directory/bridge/host.json").Path
    $client = (Resolve-Path -LiteralPath "$Directory/RelativeProxy.exe").Path
    if ($user.OpenSubKey($key) -or (Get-Process -Name RelativeProxy -ErrorAction SilentlyContinue)) {
        throw 'The bridge test requires an unused runner'
    }
    $start = [Diagnostics.ProcessStartInfo]::new((Resolve-Path -LiteralPath "$Directory/bridge/RelativeProxy.RegionHost.exe").Path)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.ArgumentList.Add((Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).allowed_origins[0])
    $bridge = $null
    $registration = $user.CreateSubKey($key)
    try {
        $registration.SetValue('', $manifest)
        $bridge = [Diagnostics.Process]::Start($start)
        if ((Invoke-InspectionRequest $bridge 'https://work.example/private') -ne 'unavailable') {
            throw 'The native bridge accepted a URL instead of a hostname'
        }
        if ((Invoke-InspectionRequest $bridge 'work.example') -ne 'opened') {
            throw 'Failed to launch the installed Desktop and show the route inspector'
        }
        if ((Invoke-InspectionRequest $bridge 'other.example') -ne 'busy') {
            throw 'The second request replaced an active editor'
        }
        Write-Output 'Installed Native Messaging to WPF navigation verified'
    } finally {
        if ($bridge) {
            $bridge.StandardInput.Close()
            if (!$bridge.WaitForExit(3000)) { $bridge.Kill() }
            $bridge.Dispose()
        }
        $ours = $registration.GetValue('') -eq $manifest
        $registration.Dispose()
        if ($ours) {
            $user.DeleteSubKey($key, $false)
        }
        foreach ($process in Get-Process -Name RelativeProxy -ErrorAction SilentlyContinue) {
            if ($process.Path -eq $client) {
                $process.Kill()
                $process.WaitForExit(5000) | Out-Null
            }
        }
    }
}

$artifacts = @(Test-Manifest $root)
$archive = @($artifacts -match '^RelativeProxyDesktop-[\d.]+-win-x64\.zip$')
if ($archive.Count -ne 1) { throw 'Expected one portable archive' }
$name = [IO.Path]::GetFileNameWithoutExtension($archive[0])
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $root $archive[0]), $scratch)
$portable = Join-Path $scratch $name
Test-Client $portable
$all = (Get-ChildItem -LiteralPath $portable -Recurse -File).Count
if ($all -ne (Get-Content -LiteralPath "$portable/SHA256SUMS.txt").Count + 1) { throw 'Unlisted portable files' }

if ($Install) {
    if ($artifacts -notcontains "$name-Setup.exe") { throw 'Installer is missing' }
    $installed = Join-Path $scratch 'Installed client'
    $null = New-Item -ItemType Directory -Path "$installed/bridge" -Force
    # Остатки прежней версии и произвольный файл, не принадлежащий установщику.
    $legacy = @("$installed/RelativeProxy.exe.config", "$installed/bridge/RelativeProxy.RegionHost.exe.config",
        "$installed/Microsoft.Bcl.AsyncInterfaces.dll", "$installed/System.Net.Http.WinHttpHandler.dll")
    $null = New-Item -ItemType File -Path ($legacy + "$installed/keep.txt")
    $quiet = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
    Invoke-PackageCheck "$root/$name-Setup.exe" ($quiet + ('/DIR="' + $installed + '"'))
    try {
        Assert-FileHash "$installed/SHA256SUMS.txt" (Get-FileHash "$portable/SHA256SUMS.txt" -Algorithm SHA256).Hash
        Test-Client $installed
        if ($env:GITHUB_ACTIONS -eq 'true' -and $env:RUNNER_ENVIRONMENT -eq 'github-hosted') {
            Test-InstalledBridge $installed
        }
        foreach ($file in $legacy) {
            if (Test-Path -LiteralPath $file) { throw "Legacy file was retained: $file" }
        }
    } finally {
        Invoke-PackageCheck "$installed/unins000.exe" $quiet
    }
    if ((Test-Path "$installed/RelativeProxy.exe") -or !(Test-Path "$installed/keep.txt")) {
        throw 'Unexpected uninstall contents'
    }
    Write-Output 'Installer upgrade layout and uninstall verified'
}

# Убираем только созданный этим запуском каталог в TEMP. При ошибке он остаётся для диагностики.
$actual = (Resolve-Path -LiteralPath $scratch).Path
$temporary = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\')
if ((Split-Path -Parent $actual) -eq $temporary -and (Split-Path -Leaf $actual) -match '^Relative Proxy checks [a-f0-9]{32}$') {
    Remove-Item -LiteralPath $actual -Recurse -Force
}
