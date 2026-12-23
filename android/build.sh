#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

# Собрать и подписать APK для указанной архитектуры, по умолчанию arm64-v8a.
set -euo pipefail
umask 077
cd "$(dirname "$0")"
root=$PWD
abi="${1:-arm64-v8a}"
python3 prepare.py "$abi"
cd .cache
export PATH="$PWD/android-15:$PATH"
sdk="$PWD/android-35/android.jar"
mkdir -p dex "$root/build"
bash "$root/compile.sh" "$sdk"

java -cp r8.jar com.android.tools.r8.D8 --min-api 29 --lib "$sdk" --output dex main.jar kotlinc/lib/kotlin-stdlib.jar annotations.jar zxing.jar "$root/libs/box.jar"

# Добавить байт-код, нативную библиотеку выбранной архитектуры и лицензии.
python3 - "$abi" "$root" <<'PY'
"""Дополнить пакет ресурсов кодом приложения, библиотекой libbox и лицензиями."""

import glob
import shutil
import sys
import zipfile
from pathlib import Path

android = Path(sys.argv[2])
shutil.copyfile("out/base.apk", "out/unsigned.apk")
with zipfile.ZipFile("out/unsigned.apk", "a", compression=8, compresslevel=5) as archive:
    for dex in glob.glob("dex/classes*.dex"):
        archive.write(dex, Path(dex).name)
    archive.write("libbox.so", f"lib/{sys.argv[1]}/libbox.so")
    for name in ("NOTICE.txt", "LICENSE"):
        archive.write(android.parent / name, f"assets/licenses/{name}")
    for name in ("sing-box-COPYING", "kotlin-LICENSE", "zxing-LICENSE"):
        archive.write(android / "licenses" / name, f"assets/licenses/{name}")
PY
zipalign -P 16 -f 4 out/unsigned.apk out/aligned.apk

# При отсутствии ключа выпуска использовать локальную тестовую подпись.
if [ -z "${RP_KEYSTORE:-}" ]; then
    RP_KEYSTORE="$PWD/local-test.p12"
    RP_PASSFILE="$PWD/local-pass"
    if [ ! -f "$RP_KEYSTORE" ]; then
        openssl rand -hex 24 > "$RP_PASSFILE"
        keytool -genkeypair -alias relative-test -keystore "$RP_KEYSTORE" -storepass:file "$RP_PASSFILE" -keyalg RSA -keysize 3072 -dname "CN=Relative Proxy Local Test" -validity 3650
    fi
fi
version=$(python3 -c 'from xml.etree import ElementTree as ET; print(ET.parse("../AndroidManifest.xml").getroot().attrib["{http://schemas.android.com/apk/res/android}versionName"])')
apk="$root/build/RelativeProxyAndroid-$version-$abi.apk"
apksigner sign --ks "$RP_KEYSTORE" --ks-pass "file:${RP_PASSFILE:?Use an absolute path to the password file}" --out "$apk" out/aligned.apk
apksigner verify --verbose --print-certs "$apk"
sha256sum "$apk"
