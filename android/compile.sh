#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

# Скомпилировать ресурсы и исходники для сборки APK или проверки без подписи.
# Первый аргумент задаёт абсолютный путь к android.jar для API 35.
set -euo pipefail
umask 077
cd "$(dirname "$0")"
root=$PWD
cd .cache
sdk=${1:?"Pass the absolute path to Android 35 android.jar"}

mkdir -p gen out
aapt2 compile --dir "$root/res" -o out/compiled.zip
aapt2 link -I "$sdk" --manifest "$root/AndroidManifest.xml" -A "$root/../shared/catalog" -A "$root/../shared/art" -o out/base.apk --java gen out/compiled.zip
javac --release 8 -d out gen/app/relativeproxy/R.java

kotlinc/bin/kotlinc "$root"/src/*/*.kt \
    -cp "$sdk:$root/libs/box.jar:zxing.jar:out" \
    -jvm-target 1.8 -d main.jar
jar uf main.jar -C out app/relativeproxy/R.class -C out 'app/relativeproxy/R$drawable.class' -C out 'app/relativeproxy/R$style.class'
