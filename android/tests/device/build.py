# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Собрать изолированный тестовый APK без изменения основного манифеста или профилей подписи."""

import os
import shutil
import subprocess
import tempfile
from pathlib import Path


def main():
    """Подготовить временное дерево исходников и использовать обычную сборку Android для эмулятора."""
    here = Path(__file__).resolve().parent
    android = here.parents[1]
    with tempfile.TemporaryDirectory() as temporary:
        root = Path(temporary)
        checkout = root / "android"
        checkout.mkdir()
        shutil.copytree(android.parent / "shared/catalog", root / "shared/catalog")
        shutil.copytree(android.parent / "shared/art", root / "shared/art")
        for name in ("NOTICE.txt", "LICENSE"):
            shutil.copyfile(android.parent / name, root / name)
        for directory in ("src", "libs", "licenses", "res"):
            shutil.copytree(android / directory, checkout / directory)
        for name in ("prepare.py", "compile.sh", "build.sh"):
            shutil.copy2(android / name, checkout / name)
        tests = checkout / "src/device"
        tests.mkdir()
        for path in (*here.glob("*.kt"), here.parent / "ManagedTests.kt"):
            shutil.copyfile(path, tests / path.name)
        manifest = (android / "AndroidManifest.xml").read_text(encoding="utf-8")
        extra = """
        <activity android:name=".EngineTest" android:exported="true"/>
        <service android:name=".TestVpn" android:exported="false"
            android:permission="android.permission.BIND_VPN_SERVICE">
            <intent-filter><action android:name="android.net.VpnService"/></intent-filter>
        </service>
        """
        (checkout / "AndroidManifest.xml").write_text(
            manifest.replace("</application>", extra + "</application>"), encoding="utf-8"
        )
        cache = checkout / ".cache"
        cache.mkdir()
        for name in ("platform.zip", "tools.zip", "kotlin.zip", "zxing.jar", "r8.jar",
                     "annotations.jar", "json.jar", "SFA-1.14.10-x86_64.apk"):
            original = android / ".cache" / name
            if original.is_file():
                shutil.copyfile(original, cache / name)
        env = os.environ.copy()
        for var in ("RP_KEYSTORE", "RP_PASSFILE"):
            env.pop(var, None)
        subprocess.run(["bash", "build.sh", "x86_64"], cwd=checkout, env=env, check=True)
        output = android / ".cache" / "device-test.apk"
        output.parent.mkdir(exist_ok=True)
        shutil.copyfile(next((checkout / "build").glob("*.apk")), output)
        print(output)


if __name__ == "__main__":
    main()
