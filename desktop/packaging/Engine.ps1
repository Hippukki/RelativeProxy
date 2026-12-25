# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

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
