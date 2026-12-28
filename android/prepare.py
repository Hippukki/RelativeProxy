# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Подготовить проверенные зависимости Android для сборки приложения через Gradle."""

import hashlib
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
CACHE = ROOT / ".cache"
BOX_JAR_SHA256 = "50605d124e5c3e670da55da7bbed1fab45e451bae672a64a28f164a62a37a547"
ENGINE_SHA256 = {
    "arm64-v8a": "d417996b3f57d32e9424c6668f947208661e52c2eab08974f063458e3e49710d",
    "x86_64": "6a8a67072bf39a2e5e2648a5344723de937d1f92fb110afb1cc951d78f9f7091",
}


def verify(path, expected):
    """Сверить SHA-256 файла path с ожидаемой строкой expected."""
    if hashlib.sha256(path.read_bytes()).hexdigest() != expected:
        raise RuntimeError(f"Контрольная сумма не совпадает для {path}")


def extract(abi):
    """Проверить официальный APK и извлечь только libbox для запрошенной архитектуры."""
    name = f"SFA-1.14.10-{abi}.apk"
    path = CACHE / name
    if not path.is_file():
        url = f"https://github.com/SagerNet/sing-box/releases/download/v1.14.10/{name}"
        partial = CACHE / f"{name}.part"
        subprocess.run(["curl", "-fsSL", "--retry", "2", url, "-o", str(partial)], check=True)
        verify(partial, ENGINE_SHA256[abi])
        partial.replace(path)
    else:
        verify(path, ENGINE_SHA256[abi])
    target = CACHE / "native" / abi / "libbox.so"
    target.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(path) as apk:
        library = apk.read(f"lib/{abi}/libbox.so")
    if not target.is_file() or target.read_bytes() != library:
        target.write_bytes(library)


def main():
    """Подготовить каталог тестов и зафиксированные привязки GoMobile."""
    CACHE.mkdir(exist_ok=True)
    verify(ROOT / "libs/box.jar", BOX_JAR_SHA256)
    if sys.argv[1:] == ["--tests-only"]:
        return
    for abi in sys.argv[1:] or ENGINE_SHA256:
        if abi not in ENGINE_SHA256:
            raise ValueError("Неподдерживаемая архитектура Android")
        extract(abi)


if __name__ == "__main__":
    main()
