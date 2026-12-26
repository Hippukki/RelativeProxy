// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONObject

/**
 * Политика пакета. Счётчики хранятся отдельно от настроек.
 *
 * @property profile Идентификатор ограничиваемого профиля.
 * @property bytes Размер пакета в байтах на один расчётный период.
 * @property day День начала периода, от 1 до 31.
 * @property warn Порог однократного предупреждения в процентах.
 * @property stop Признак остановки платного выхода при достижении лимита.
 */
internal data class TrafficLimit(
    val profile: String,
    val bytes: Long,
    val day: Int = 1,
    val warn: Int = 80,
    val stop: Boolean = true,
) {
    init {
        checkId(profile)
        require(bytes in 1..1_000_000_000_000_000L && day in 1..31 && warn in 1..100)
    }

    /** Сохранить параметры периода и действие при достижении лимита. */
    fun json() =
        obj("profile" to profile, "bytes" to bytes, "day" to day, "warn" to warn, "stop" to stop)

    companion object {
        /**
         * Перевести введённые гигабайты в целые байты без округления и проверить поля периода.
         *
         * @param profile Ключ ограничиваемого профиля.
         * @param amount Размер в гигабайтах с точкой или запятой.
         * @param start День начала периода.
         * @param warning Порог однократного предупреждения в процентах.
         * @param stop Приостановить передачи при исчерпании пакета.
         * @return Проверенное ограничение для предпросмотра.
         */
        fun fromInput(
            profile: String,
            amount: String,
            start: String,
            warning: String,
            stop: Boolean,
        ): TrafficLimit {
            try {
                val value = amount.trim().replace(',', '.')
                require(value.length <= 18 && value.all { it in '0'..'9' || it == '.' })
                val bytes = value.toBigDecimal().movePointRight(9).longValueExact()
                return TrafficLimit(
                    profile,
                    bytes,
                    start.trim().toInt(),
                    warning.trim().toInt(),
                    stop,
                )
            } catch (_: Exception) {
                throw DisplayIssue("Проверьте размер пакета, день от 1 до 31 и порог от 1 до 100%.")
            }
        }

        /** Загрузить и проверить запись из снимка настроек. */
        fun read(json: JSONObject) =
            with(json) {
                TrafficLimit(
                    str("profile"),
                    integer("bytes"),
                    get("day") as Int,
                    get("warn") as Int,
                    flag("stop"),
                )
            }
    }
}
