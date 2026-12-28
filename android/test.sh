#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

# Прогон модели и, при передаче двух путей, проверка RP1/RP2 с реальным Desktop.
set -euo pipefail
args=()
if [[ $# -eq 2 ]]; then
    args=("-PrpDesktop=$(realpath "$1")" "-PrpQr=$(realpath "$2")")
elif [[ $# -ne 0 ]]; then
    echo "Expected paths to RelativeProxy.Tests.dll and the QR fixture" >&2
    exit 2
fi
cd "$(dirname "$0")"
bash gradlew --console=plain -PrpAbi=x86_64 testDebugUnitTest "${args[@]}"
cd .cache
if command -v sing-box >/dev/null; then
    for file in config[0-4].json config-managed.json config-sites.json config-probe.json; do
        sing-box check -c "$file"
    done
fi
