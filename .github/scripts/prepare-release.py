# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Проверить пакеты одного запуска Actions и подготовить файлы для GitHub Releases."""

import hashlib
import json
import os
import re
import shutil
import subprocess
from pathlib import Path
from xml.etree import ElementTree
from zipfile import ZIP_DEFLATED, ZipFile

PACKAGES = Path("packages")
WINDOWS = PACKAGES / "RelativeProxy-Windows-x64"
CHROME = PACKAGES / "RelativeProxy-Chrome"
ANDROID = PACKAGES / "RelativeProxy-Android-release"
RELEASE = Path("release")
CERT_SHA256 = "40888050f10bac6489f0acdaab88fd2a4829f4c7b35b0987dd0c0414c5a0df2c"


def checksum(path):
    """Вернуть строку SHA-256 для файла path в формате sha256sum."""
    return f"{hashlib.sha256(path.read_bytes()).hexdigest()}  {path.name}"


def copy_packages(folder, names):
    """Сверить состав и контрольные суммы пакетов names перед копированием из folder."""
    expected = (folder / "SHA256SUMS.txt").read_text(encoding="utf-8").splitlines()
    if sorted(expected) != sorted(checksum(folder / name) for name in names):
        raise ValueError(f"Состав или контрольные суммы пакетов изменились в {folder}")
    for name in names:
        shutil.copyfile(folder / name, RELEASE / name)


def verify_license(archive, directory):
    """Сверить лицензию и дополнительные условия в ZIP или APK с исходниками выпуска."""
    for name in ("LICENSE", "NOTICE.txt"):
        packaged = archive.read(f"{directory}/{name}").decode("utf-8")
        # У Windows и Linux могут различаться окончания строк.
        if packaged.replace("\r\n", "\n") != Path(name).read_text(encoding="utf-8"):
            raise ValueError(f"{name} в {archive.filename} отличается от файла в репозитории")


def verify_apk(path, abi):
    """Проверить подпись выпуска и наличие сетевой библиотеки для архитектуры abi."""
    signer = shutil.which("apksigner")
    if not signer:
        raise RuntimeError("Добавьте Android Build Tools в PATH")
    output = subprocess.check_output([signer, "verify", "--print-certs", path], text=True)
    if re.findall(r"Signer #\d+ certificate SHA-256 digest: (\w+)", output) != [CERT_SHA256]:
        raise ValueError(f"Неожиданный сертификат подписи в {path}")
    with ZipFile(path) as apk:
        apk.getinfo(f"lib/{abi}/libbox.so")
        platforms = {name.split("/")[1] for name in apk.namelist() if name.startswith("lib/") and name.endswith(".so")}
        if platforms != {abi}:
            raise ValueError(f"В {path} неожиданные архитектуры {platforms}")
        apk.getinfo("assets/globe.txt")
        apk.getinfo("assets/licenses/Inter.txt")
        fonts = {apk.read(name) for name in apk.namelist() if name.endswith(".ttf")}
        for font in Path("shared/fonts").glob("Inter-*.ttf"):
            if font.read_bytes() not in fonts:
                raise ValueError(f"Нет шрифта {font.name} в {path}")
        verify_license(apk, "assets/licenses")


def main():
    """Собрать пять файлов, общий список сумм и описание выпуска с прямыми ссылками."""
    RELEASE.mkdir()
    (portable,) = WINDOWS.glob("RelativeProxyDesktop-*-win-x64.zip")
    desktop = portable.name.removeprefix("RelativeProxyDesktop-").removesuffix("-win-x64.zip")
    installer = f"{portable.stem}-Setup.exe"
    with ZipFile(portable) as package:
        verify_license(package, portable.stem)
    copy_packages(WINDOWS, [installer, portable.name])

    chrome = json.loads((CHROME / "manifest.json").read_text(encoding="utf-8"))["version"]
    extension = f"RelativeProxyChrome-{chrome}.zip"
    with ZipFile(RELEASE / extension, "x", ZIP_DEFLATED) as archive:
        for path in sorted(CHROME.rglob("*")):
            if path.is_file():
                archive.write(path, Path("extension") / path.relative_to(CHROME))
    with ZipFile(RELEASE / extension) as archive:
        verify_license(archive, "extension")
        for item in ("fonts/Inter-Regular.woff2", "fonts/Inter-Bold.woff2", "fonts/Inter.txt", "Lucide.txt"):
            archive.getinfo(f"extension/{item}")

    manifest = ElementTree.parse("android/AndroidManifest.xml").getroot()
    android = manifest.attrib["{http://schemas.android.com/apk/res/android}versionName"]
    apks = {abi: f"RelativeProxyAndroid-{android}-{abi}.apk" for abi in ("arm64-v8a", "x86_64")}
    for abi, name in apks.items():
        verify_apk(ANDROID / name, abi)
    copy_packages(ANDROID, apks.values())

    sums = "".join(checksum(path) + "\n" for path in sorted(RELEASE.iterdir()))
    (RELEASE / "SHA256SUMS.txt").write_text(sums, encoding="utf-8")
    repo = f"{os.environ['GITHUB_SERVER_URL']}/{os.environ['GITHUB_REPOSITORY']}"
    tag = os.environ["GITHUB_REF_NAME"]
    url = f"{repo}/releases/download/{tag}"
    notes = f"""## Скачать

| Клиент | Файлы |
| --- | --- |
| Windows 10 и 11 x64 · {desktop} | [Установщик]({url}/{installer}) · [Переносимая версия]({url}/{portable.name}) |
| Chrome 119+ · {chrome} | [Расширение ZIP]({url}/{extension}) |
| Android 10+ · {android} | [APK для телефонов ARM64]({url}/{apks['arm64-v8a']}) · [APK для x86_64]({url}/{apks['x86_64']}) |

Расширение уже входит в Desktop. Для отдельной установки распакуйте ZIP и выберите папку `extension` в режиме разработчика на `chrome://extensions`.

**Android.** При переходе с тестовой сборки сначала сохраните данные профилей. Из-за смены подписи потребуется удалить старое приложение вместе с его настройками.

[Контрольные суммы SHA-256]({url}/SHA256SUMS.txt) · [Инструкции по установке]({repo}/tree/{tag}#readme)

[Исходники выпуска]({repo}/tree/{tag}) · [GPL-3.0-or-later]({repo}/blob/{tag}/LICENSE) · [Авторство и дополнительные условия]({repo}/blob/{tag}/NOTICE.txt)
"""
    Path("release-notes.md").write_text(notes, encoding="utf-8")


if __name__ == "__main__":
    main()
