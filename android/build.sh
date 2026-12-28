#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

# Сборка Gradle создаёт выровненный APK. Секреты подписи получает только apksigner.
set -euo pipefail
umask 077
cd "$(dirname "$0")"
root=$PWD
abi="${1:-arm64-v8a}"
sdk="${ANDROID_HOME:-${ANDROID_SDK_ROOT:-}}"
if [[ -n "$sdk" ]]; then export PATH="$sdk/build-tools/35.0.0:$PATH"; fi
bash gradlew --console=plain -PrpAbi="$abi" assembleRelease
mapfile -t output < <(find build/outputs/apk/release -maxdepth 1 -name '*-unsigned.apk')
[[ ${#output[@]} -eq 1 ]] || { echo "Expected exactly one unsigned release APK" >&2; exit 1; }
input="$root/${output[0]}"
zipalign -c -P 16 4 "$input"
package=$(aapt dump badging "$input")
grep -q "^package: name='app\.relativeproxy' " <<<"$package"
grep -Eq "^native-code: '$abi'[[:space:]]*$" <<<"$package"
if grep -q '^application-debuggable' <<<"$package"; then
    echo "Expected a release APK" >&2
    exit 1
fi
cd .cache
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
apksigner sign --ks "$RP_KEYSTORE" --ks-pass "file:${RP_PASSFILE:?Use an absolute path to the password file}" --out "$apk" "$input"
apksigner verify --verbose --print-certs "$apk"
sha256sum "$apk"
