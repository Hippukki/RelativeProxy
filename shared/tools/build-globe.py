# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Создать общий атлас из локальной копии Natural Earth. Запускать только при обновлении карты.

python3 shared/tools/build-globe.py /путь/к/natural-earth-vector
https://github.com/nvkelso/natural-earth-vector/tree/ca96624a56bd078437bca8184e78163e5039ad19
Данные Natural Earth в общественном достоянии. https://www.naturalearthdata.com/about/terms-of-use/
"""

import argparse
import hashlib
import json
import math
import struct
from pathlib import Path


def source(path, checksum):
    """Сверить версию входного слоя до чтения геометрии и полей dBASE."""
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != checksum:
        raise ValueError(f"Изменилась версия слоя {path.name}")
    return data


def coordinates(data):
    """Прочитать только код территории и место её подписи на карте."""
    count, start, stride = struct.unpack_from("<IHH", data, 4)
    fields = {}
    offset = 1
    for pos in range(32, start - 1, 32):
        size = data[pos + 16]
        fields[data[pos:pos + 11].rstrip(b"\0").decode()] = slice(offset, offset + size)
        offset += size
    for i in range(count):
        row = data[start + i * stride:start + (i + 1) * stride]
        code = row[fields["ISO_A2_EH"]].strip(b"\0 ").decode()
        if len(code) == 2 and code.isalpha() and code != "XD":
            yield code, float(row[fields["LABEL_Y"]]), float(row[fields["LABEL_X"]])


def land_rows(data):
    """Пересечь параллели с береговой линией. К полюсам окружность и число точек уменьшаются."""
    rings = [ring for f in json.loads(data)["features"] for ring in f["geometry"]["coordinates"]]
    for row in range(120):
        lat = (row + 0.5) * 1.5 - 90
        count = round(240 * math.cos(math.radians(lat)))
        land = ["."] * count
        for ring in rings:
            edges = sorted(
                x1 + (lat - y1) * (x2 - x1) / (y2 - y1)
                for (x1, y1), (x2, y2) in zip(ring, ring[1:])
                if (y1 > lat) != (y2 > lat)
            )
            for west, east in zip(edges[::2], edges[1::2]):
                for i in range(round((west + 180) * count / 360), round((east + 180) * count / 360)):
                    land[i] = "." if land[i] == "x" else "x"
        yield f"@ {lat} {''.join(land)}"


def main():
    """Собрать координаты стран и заполнить пропуски из слоя отдельных территорий."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    root = parser.parse_args().root
    labels = root / "10m_cultural"
    countries = source(labels / "ne_10m_admin_0_countries.dbf",
                       "ca96066b8043ade5d34e3711eab3d75dbfad11faf77a6d4b6211c6da5583ca7d")
    units = source(labels / "ne_10m_admin_0_map_units.dbf",
                   "9d7ca9d63c194f6bb85b4fafe8968947554a37721f9ce96efa3629972f94c028")
    land = source(root / "geojson/ne_110m_land.geojson",
                  "9e0729ee253ca7d7a5c4ae9395fb1902264c5377c52e224d13dd85010e2835d9")
    markers = {}
    for layer in (countries, units):
        for code, lat, lon in coordinates(layer):
            markers.setdefault(code, f"{code} {lat:.4f} {lon:.4f}")
    rows = [markers[key] for key in sorted(markers)]
    rows.extend(land_rows(land))
    target = Path(__file__).resolve().parents[1] / "art/globe.txt"
    target.write_bytes(("\n".join(rows) + "\n").encode("ascii"))


if __name__ == "__main__":
    main()
