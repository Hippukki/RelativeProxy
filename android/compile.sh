#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

# Для сборки интерфейса и статической проверки достаточно SDK из ANDROID_HOME.
set -euo pipefail
cd "$(dirname "$0")"
if [[ $# -gt 0 ]]; then
    export ANDROID_HOME="$(cd "$(dirname "$1")/../.." && pwd)"
fi
bash gradlew --console=plain compileDebugKotlin compileDeviceCheckKotlin
