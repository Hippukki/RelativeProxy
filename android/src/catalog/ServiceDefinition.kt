// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONObject

/**
 * Проверенный состав набора и известные ограничения.
 *
 * @property id Постоянный идентификатор набора.
 * @property name Отображаемое название сервиса.
 * @property domains Домены с поддоменами.
 * @property windows Имена программ Windows.
 * @property android Идентификаторы приложений Android.
 * @property coverage Описание границ покрытия.
 */
internal class ServiceDefinition
private constructor(
    val id: String,
    val name: String,
    val domains: List<String>,
    val windows: List<String>,
    val android: List<String>,
    val coverage: String,
) {
    /** Условия обеих платформ с проверкой нормализованного имени. */
    val members =
        domains.map { RouteMember("domain", it) } +
            windows.map { RouteMember("windows", it) } +
            android.map { RouteMember("android", it) }

    init {
        checkId(id)
        checkLabel(name, 64)
        checkLabel(coverage, 512)
        require(members.size in 1..512 && members.distinct().size == members.size)
    }

    /** Показать точный состав до назначения группе. */
    fun description() =
        name +
            " · Полное покрытие не подтверждено\n" +
            coverage +
            "\nСайты и поддомены · " +
            domains.joinToString() +
            "\nAndroid · " +
            android.joinToString().ifBlank { "Нет приложений" } +
            "\nWindows · " +
            windows.joinToString().ifBlank { "Нет приложений" }

    companion object {
        /** Прочитать определение с проверкой ограничения размера каждого набора. */
        fun read(json: JSONObject) =
            with(json) {
                ServiceDefinition(
                    str("id"),
                    str("name"),
                    getJSONArray("domains").strings(512),
                    getJSONArray("windows").strings(512),
                    getJSONArray("android").strings(512),
                    str("coverage"),
                )
            }
    }
}
