# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Подготовить проверенные зависимости Android для сборки в Linux x86_64."""

import hashlib
import subprocess
import sys
import zipfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parent
CACHE = ROOT / ".cache"
GOOGLE = "https://dl.google.com/android/repository/"
MAVEN = "https://repo.maven.apache.org/maven2/"
DEPENDENCIES = [
    (
        "platform.zip",
        GOOGLE + "platform-35_r02.zip",
        "0988cacad01b38a18a47bac14a0695f246bc76c1b06c0eeb8eb0dc825ab0c8e0",
    ),
    (
        "tools.zip",
        GOOGLE + "build-tools_r35_linux.zip",
        "bd3a4966912eb8b30ed0d00b0cda6b6543b949d5ffe00bea54c04c81e1561d88",
    ),
    (
        "kotlin.zip",
        "https://github.com/JetBrains/kotlin/releases/download/v2.2.21/kotlin-compiler-2.2.21.zip",
        "a623871f1cd9c938946948b70ef9170879f0758043885bbd30c32f024e511714",
    ),
    (
        "zxing.jar",
        MAVEN + "com/google/zxing/core/3.5.3/core-3.5.3.jar",
        "8d8064c1636fdaef7189dd9055c7d59950a8940a12f2293956446ec3c109fd82",
    ),
    (
        "r8.jar",
        "https://dl.google.com/dl/android/maven2/com/android/tools/r8/8.13.17/r8-8.13.17.jar",
        "d31fd0dc751d48740009cdd9a485126acb1d0d14c59b9f05579479940f4adf74",
    ),
    (
        "annotations.jar",
        MAVEN + "org/jetbrains/annotations/24.1.0/annotations-24.1.0.jar",
        "27a770dc7ce50500918bb8c3c0660c98290630ec796b5e3cf6b90f403b3033c6",
    ),
    (
        "json.jar",
        MAVEN + "org/json/json/20250517/json-20250517.jar",
        "3ea61b2a06e31edf1c91134fe9106b0ebb16628be169f3db75bc7a2b06b45796",
    ),
]
TEST_FILES = {"kotlin.zip", "zxing.jar", "json.jar"}
BOX_JAR_SHA256 = "50605d124e5c3e670da55da7bbed1fab45e451bae672a64a28f164a62a37a547"
ENGINE_SHA256 = {
    "arm64-v8a": "d417996b3f57d32e9424c6668f947208661e52c2eab08974f063458e3e49710d",
    "x86_64": "6a8a67072bf39a2e5e2648a5344723de937d1f92fb110afb1cc951d78f9f7091",
}


def verify(path, expected):
    """Сверить SHA-256 файла path с ожидаемой строкой expected."""
    if hashlib.sha256(path.read_bytes()).hexdigest() != expected:
        raise RuntimeError(f"Контрольная сумма не совпадает для {path}")


def ensure(item):
    """Получить зависимость и распаковать архив после проверки.

    item содержит имя файла, адрес загрузки и ожидаемую сумму SHA-256.
    """
    name, url, expected = item
    path = CACHE / name
    if not path.exists():
        partial = CACHE / f"{name}.part"
        subprocess.run(["curl", "-fsSL", "--retry", "2", url, "-o", partial], check=True)
        verify(partial, expected)
        partial.replace(path)
    else:
        verify(path, expected)
    if path.suffix == ".zip":
        subprocess.run(["unzip", "-qo", name], cwd=CACHE, check=True)


def dependencies(abi, tests_only):
    """Выбрать файлы для архитектуры abi или только для JVM-тестов при tests_only.

    Вернуть зависимости и имя APK, из которого извлекается библиотека ядра.
    """
    if abi not in ENGINE_SHA256:
        raise ValueError("Неподдерживаемая архитектура Android")
    if tests_only:
        return [item for item in DEPENDENCIES if item[0] in TEST_FILES], None

    archive = f"SFA-1.14.10-{abi}.apk"
    url = f"https://github.com/SagerNet/sing-box/releases/download/v1.14.10/{archive}"
    return DEPENDENCIES + [(archive, url, ENGINE_SHA256[abi])], archive


def main():
    """Подготовить кеш тестов или комплект для сборки выбранной архитектуры."""
    tests_only = sys.argv[1:] == ["--tests-only"]
    abi = sys.argv[1] if len(sys.argv) > 1 and not tests_only else "arm64-v8a"
    files, archive = dependencies(abi, tests_only)
    CACHE.mkdir(exist_ok=True)
    with ThreadPoolExecutor(4) as pool:
        list(pool.map(ensure, files))
    verify(ROOT / "libs/box.jar", BOX_JAR_SHA256)
    if archive:
        with zipfile.ZipFile(CACHE / archive) as source:
            (CACHE / "libbox.so").write_bytes(source.read(f"lib/{abi}/libbox.so"))


if __name__ == "__main__":
    main()
