#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

# Только для одноразового рабочего каталога CI и нового виртуального устройства.
set -euo pipefail
export PATH="$ANDROID_HOME/cmdline-tools/latest/bin:$ANDROID_HOME/platform-tools:$ANDROID_HOME/emulator:$PATH"
system="system-images;android-35;default;x86_64"
sdkmanager "emulator" "$system"
export ANDROID_USER_HOME="$RUNNER_TEMP/virtual"
export ANDROID_EMULATOR_HOME="$ANDROID_USER_HOME"
export ANDROID_AVD_HOME="$ANDROID_USER_HOME/avd"
mkdir -p "$ANDROID_AVD_HOME"
device="$ANDROID_AVD_HOME/overview.avd"
echo no | avdmanager create avd --name overview --package "$system" --path "$device"
test -s "$device/config.ini"
printf 'avd.ini.encoding=UTF-8\npath=%s\ntarget=android-35\n' "$device" >"$ANDROID_AVD_HOME/overview.ini"
emulator -list-avds | grep -Fx overview
adb start-server
if [[ -c /dev/kvm && ! -w /dev/kvm ]]; then
    sudo setfacl -m "u:$(id -un):rw" /dev/kvm
fi
emulator -avd overview -no-window -no-snapshot -no-boot-anim -no-audio -no-metrics -gpu swiftshader >"$RUNNER_TEMP/emulator.log" 2>&1 &
emulator_pid=$!
trap 'kill "$emulator_pid" 2>/dev/null || true' EXIT
sleep 8
kill -0 "$emulator_pid" || { tail -40 "$RUNNER_TEMP/emulator.log"; exit 1; }

# Подготовить изолированную копию. Сеть и опрос подписок для снимка отключены.
mkdir "$RUNNER_TEMP/sample"
cp -R android shared NOTICE.txt LICENSE "$RUNNER_TEMP/sample/"
cd "$RUNNER_TEMP/sample/android"
cp tests/overview/Sample.kt src/ui/
sed -i '/android.permission.INTERNET/d' AndroidManifest.xml
sed -i -e 's/data = Vault.load(this)/data = sampleSettings()\n            Tunnel.example(data)/' \
       -e '/\.associate { it.activityInfo.packageName/s/$/ + ("example.bank" to "Банк Онлайн")/' \
       -e 's/mainHandler.post(tick)/captureSample()/' \
       -e '/journal.error("VaultReadFailed", error)/a\            throw error' src/ui/Main.kt
sed -i '/^    companion object {/a\        internal fun example(settings: ClientSettings) { state = sampleStatus(settings); startedAt = android.os.SystemClock.elapsedRealtime() - 6000L }' src/vpn/Tunnel.kt
bash build.sh x86_64
timeout 90 adb wait-for-device || { tail -40 "$RUNNER_TEMP/emulator.log"; exit 1; }
for i in {1..100}; do
    if [[ $(adb shell getprop sys.boot_completed | tr -d '\r') == 1 ]]; then break; fi
    sleep 2
done
# При жестовой навигации обе команды под пакетом входят в кадр 720 × 1440.
if adb shell cmd overlay enable-exclusive --category com.android.internal.systemui.navbar.gestural; then
    adb shell wm size 720x1440
else
    adb shell wm size 720x1488
fi
adb shell wm density 320
adb shell input keyevent KEYCODE_WAKEUP
adb shell wm dismiss-keyguard
sleep 2
adb install build/*.apk
adb shell am start -W -n app.relativeproxy/.Main
screen=/sdcard/Android/data/app.relativeproxy/files/overview.png
for i in {1..30}; do
    if adb shell test -s "$screen"; then
        adb pull "$screen" "$GITHUB_WORKSPACE/overview.png"
        exit 0
    fi
    sleep 1
done
adb logcat -d -b crash -t 45
exit 1
