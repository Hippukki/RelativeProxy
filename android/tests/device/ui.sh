#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

# Только указанный эмулятор и отдельный debug-пакет с вымышленными профилями.
set -euo pipefail
cd "$(dirname "$0")/../.."
serial=${1:-}
[[ $serial =~ ^emulator-[0-9]+$ ]] || { echo "Specify a test emulator, e.g. emulator-5554" >&2; exit 2; }
device=(adb -s "$serial")
"${device[@]}" emu avd name
bash gradlew --console=plain -PrpAbi=x86_64 assembleDebug assembleDebugAndroidTest
"${device[@]}" install -r -t build/outputs/apk/debug/*.apk
"${device[@]}" install -r -t build/outputs/apk/androidTest/debug/*.apk
"${device[@]}" shell am instrument -w -r -e screenshots true \
  app.relativeproxy.debug.test/androidx.test.runner.AndroidJUnitRunner | tee build/device-ui.txt
mkdir -p build/screens
"${device[@]}" pull /sdcard/Android/data/app.relativeproxy.debug/files/screens/. build/screens/
grep -Eq '^OK \([1-9][0-9]* tests?\)' build/device-ui.txt
