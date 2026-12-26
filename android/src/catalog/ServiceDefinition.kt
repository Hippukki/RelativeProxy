// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray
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
 * @property full Точные имена без поддоменов.
 * @property release Тег принятого выпуска.
 * @property source Имя из V2Fly либо отсутствие для местного списка.
 */
internal class ServiceDefinition(
    val id: String,
    val name: String,
    val domains: List<String>,
    val windows: List<String>,
    val android: List<String>,
    val coverage: String,
    val full: List<String> = emptyList(),
    val release: String? = null,
    val source: String? = null,
) {
    /** Условия обеих платформ с проверкой нормализованного имени. */
    val members =
        domains.map { RouteMember(if ('.' in it) "domain" else "tld", it) } +
            full.map { RouteMember("full", it) } +
            windows.map { RouteMember("windows", it) } +
            android.map { RouteMember("android", it) }

    init {
        checkId(id)
        checkLabel(name, 64)
        checkLabel(coverage, 512)
        if (source == null) require(release == null && full.isEmpty() && domains.all { '.' in it })
        else
            require(
                source.matches(Regex("[a-z0-9!-]{1,64}")) &&
                    V2FlyRelease.validTag(release.orEmpty())
            )
        val maximum = if (source == null) 512 else ClientSettings.MAX_RULES
        require(members.size in 1..maximum && members.distinct().size == members.size)
    }

    /** Полное имя для заполнения проверки маршрута. */
    val sample
        get() = (domains.asSequence() + full.asSequence()).firstOrNull { '.' in it }

    /** Показать точный состав до назначения группе. */
    fun description() =
        name +
            (release?.let { " · " + it } ?: "") +
            " · Полное покрытие не подтверждено\n" +
            coverage +
            "\nСайты и поддомены · " +
            domains.joinToString() +
            (if (full.isEmpty()) "" else "\nТолько точные хосты · " + full.joinToString()) +
            "\nAndroid · " +
            android.joinToString().ifBlank { "Нет приложений" } +
            "\nWindows · " +
            windows.joinToString().ifBlank { "Нет приложений" }

    /** Только принятые адреса и приложения. На принимающем устройстве версия может отличаться. */
    fun json() =
        obj(
                "id" to id,
                "name" to name,
                "coverage" to coverage,
                "windows" to JSONArray(windows),
                "android" to JSONArray(android),
                "domains" to JSONArray(domains),
                "full" to JSONArray(full),
            )
            .put("release", release)
            .put("source", source)

    companion object {
        /** Прочитать определение с проверкой ограничения размера каждого набора. */
        fun read(json: JSONObject) =
            with(json) {
                ServiceDefinition(
                    str("id"),
                    str("name"),
                    getJSONArray("domains").strings(ClientSettings.MAX_RULES),
                    getJSONArray("windows").strings(512),
                    getJSONArray("android").strings(512),
                    str("coverage"),
                    if (has("full")) getJSONArray("full").strings(ClientSettings.MAX_RULES)
                    else emptyList(),
                    nullableText("release"),
                    nullableText("source"),
                )
            }
    }
}
