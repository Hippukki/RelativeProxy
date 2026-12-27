#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

# Собрать JVM-тесты модели. Аргументы передают пути к RelativeProxy.Tests.dll и тестовому QR-коду.
set -eu
cd "$(dirname "$0")"
root=$PWD
cd .cache

kotlinc/bin/kotlinc \
    "$root"/src/model/*.kt \
    "$root/src/ui/Globe.kt" \
    "$root/src/vpn/Status.kt" \
    "$root/src/vpn/ExitReading.kt" \
    "$root/src/pairing/PairClient.kt" \
    "$root"/src/routing/*.kt \
    "$root"/src/subscriptions/*.kt \
    "$root"/src/catalog/*.kt \
    "$root"/src/traffic/*.kt \
    "$root/src/diagnostics/Severity.kt" \
    "$root/src/diagnostics/LogRow.kt" \
    "$root/src/diagnostics/EventJournal.kt" \
    "$root/src/diagnostics/NetworkFlow.kt" \
    "$root/src/diagnostics/EngineEvents.kt" \
    "$root/tests/JournalTests.kt" \
    "$root/tests/ManagedTests.kt" \
    "$root/tests/SettingsTests.kt" \
    "$root/tests/SubscriptionTests.kt" \
    "$root/tests/CatalogTests.kt" \
    "$root/tests/GroupTests.kt" \
    "$root/tests/TrafficTests.kt" \
    "$root/tests/TransferTests.kt" \
    "$root/tests/LocalSocket.kt" \
    "$root/tests/Contract.kt" \
    -cp json.jar:zxing.jar -include-runtime -d contract.jar

java -cp contract.jar:json.jar:zxing.jar app.relativeproxy.ContractKt "$@"

if command -v sing-box >/dev/null; then
    for file in config[0-4].json config-managed.json config-sites.json config-probe.json; do
        sing-box check -c "$file"
    done
fi
