// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate
import org.json.JSONArray
import org.json.JSONObject

/**
 * Отдельный календарный день. Общие суммы строятся из этих строк без добавления промежуточных
 * итогов.
 *
 * @property day Местная дата устройства.
 */
internal class TrafficDay(val day: LocalDate) {
    /** Сводные строки по разрезам фактических соединений. */
    val rows = linkedMapOf<TrafficKey, TrafficRow>()

    /** Однократные предупреждения, уже отправленные за период. */
    val alerts = mutableSetOf<String>()

    /** Прибавить новую порцию и сохранить сведения об уведомлениях. */
    fun merge(other: TrafficDay) {
        require(day == other.day)
        for ((key, row) in other.rows) rows.getOrPut(key) { TrafficRow(key) }.add(row.up, row.down)
        alerts.addAll(other.alerts)
    }

    /** Сериализовать дневную статистику перед защищённой записью. */
    fun bytes() =
        obj(
                "day" to day.toString(),
                "alerts" to JSONArray(alerts),
                "rows" to JSONArray(rows.values.map { it.json() }),
            )
            .toString()
            .toByteArray()

    companion object {
        /** Отклонить повреждённую или подменённую запись дня. */
        fun parse(bytes: ByteArray, day: LocalDate): TrafficDay {
            require(bytes.size <= ClientSettings.MAX_BYTES)
            val json = JSONObject(bytes.toString(Charsets.UTF_8))
            require(json.str("day") == day.toString())
            val result = TrafficDay(day)
            result.alerts.addAll(json.getJSONArray("alerts").strings(32768))
            json
                .getJSONArray("rows")
                .readItems(100000) { TrafficRow.read(this) }
                .forEach { require(result.rows.put(it.key, it) == null) }
            return result
        }
    }
}
