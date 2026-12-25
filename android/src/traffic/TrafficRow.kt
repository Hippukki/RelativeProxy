// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONObject

/**
 * Итоги одной строки отправленных и полученных данных.
 *
 * @property key Уникальное сочетание признаков.
 * @property up Передано байтов.
 * @property down Получено байтов.
 */
internal data class TrafficRow(val key: TrafficKey, var up: Long = 0, var down: Long = 0) {
    /** Общий расход по обеим сторонам передачи. */
    val total
        get() = Math.addExact(up, down)

    init {
        require(up >= 0 && down >= 0 && total >= 0)
    }

    /** Учесть только приращения после вычитания предыдущего итога. */
    fun add(sent: Long, received: Long) {
        require(sent >= 0 && received >= 0)
        up = Math.addExact(up, sent)
        down = Math.addExact(down, received)
    }

    /** Подготовить сводку без адресов к шифрованию. */
    fun json() =
        with(key) {
            obj(
                    "direction" to direction,
                    "profile" to profile,
                    "group" to group,
                    "label" to label,
                    "up" to up,
                    "down" to down,
                )
                .put("service", service)
                .put("app", app)
        }

    companion object {
        /** Прочитать и проверить хранимые счётчики. */
        fun read(json: JSONObject) =
            with(json) {
                TrafficRow(
                    TrafficKey(
                        str("direction"),
                        str("profile"),
                        str("group"),
                        str("label"),
                        nullableText("service"),
                        nullableText("app"),
                    ),
                    integer("up"),
                    integer("down"),
                )
            }
    }
}
