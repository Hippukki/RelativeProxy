# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Собрать проверочный APK с отдельным applicationId и тестовой подписью Gradle."""

import os
import shutil
import subprocess
from pathlib import Path


def main():
    """В релиз не попадают EngineTest, TestVpn и тестовые примеры."""
    android = Path(__file__).resolve().parents[2]
    command = ["gradlew.bat"] if os.name == "nt" else ["bash", "gradlew"]
    if os.name == "nt":
        command[0] = str(android / command[0])
    subprocess.run(command + ["-PrpAbi=x86_64", "assembleDeviceCheck"], cwd=android, check=True)
    (apk,) = (android / "build/outputs/apk/deviceCheck").glob("*.apk")
    output = android / ".cache/device-test.apk"
    shutil.copyfile(apk, output)
    print(output)


if __name__ == "__main__":
    main()
