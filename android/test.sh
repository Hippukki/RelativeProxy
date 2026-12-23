#!/usr/bin/env bash
# Собрать JVM-тесты модели. Аргументы передают пути к Tests.dll и тестовому QR-коду.
set -eu
cd "$(dirname "$0")"
root=$PWD
cd .cache

kotlinc/bin/kotlinc \
    "$root"/src/model/*.kt \
    "$root/src/pairing/PairClient.kt" \
    "$root/src/routing/Config.kt" \
    "$root/tests/Contract.kt" \
    -cp json.jar:zxing.jar -include-runtime -d contract.jar

java -cp contract.jar:json.jar:zxing.jar app.relativeproxy.ContractKt "$@"

if command -v sing-box >/dev/null; then
    for file in config[012].json; do
        sing-box check -c "$file"
    done
fi
