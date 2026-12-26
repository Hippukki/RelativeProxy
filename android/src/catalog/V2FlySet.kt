// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Границы и совместимость набора до его выбора.
 *
 * @property name Исходное имя V2Fly.
 * @property offset Начало условий в тексте выпуска.
 * @property count Число строк до устранения повторов.
 * @property unsupported Число условий regexp и keyword.
 */
internal class V2FlySet(val name: String, val offset: Int, val count: Int, val unsupported: Int) {
    /** Категория может захватить сразу несколько независимых сервисов. */
    val broad =
        name.startsWith("category-") ||
            name.startsWith("geolocation-") ||
            name.startsWith("tld-") ||
            name == "cn" ||
            name == "private"
}
