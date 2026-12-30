// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray
import org.json.JSONObject

/**
 * Назначение, явное поведение при отказе и правило высшего приоритета.
 *
 * @property name Название группы в списке маршрутов.
 * @property items Состав группы сайтов, программ и сервисов.
 * @property id Постоянный ключ назначения.
 * @property target Тип основного назначения.
 * @property ref Идентификатор конкретного подключения либо группы серверов.
 * @property failure Действие при недоступности выбранного выхода.
 * @property backup Идентификатор профиля, явно разрешённого для резерва.
 * @property paused Признак остановки назначенного трафика до выбора замены.
 * @property alwaysDirect Признак безусловного прямого маршрута приложения.
 * @property disabled Выключенное при переносе правило пропускается при поиске маршрута.
 * @property protectUnknownApp Прежнее правило для приложений, которые не удалось распознать.
 */
internal data class RouteGroup(
    val name: String,
    val items: List<RouteMember>,
    val id: String = newId(),
    val target: String = "direct",
    val ref: String? = null,
    val failure: String = "stop",
    val backup: String? = null,
    val paused: Boolean = false,
    val alwaysDirect: Boolean = false,
    val disabled: Boolean = false,
    val protectUnknownApp: Boolean = false,
) {
    init {
        checkId(id)
        checkLabel(name, 80)
        require(
            (id == "default") == items.isEmpty() && items.distinctBy { it.key }.size == items.size
        )
        if (target == "profile" || target == "pool") checkId(requireNotNull(ref))
        else require(ref == null && target in setOf("active", "direct"))
        if (failure == "backup") checkId(requireNotNull(backup))
        else require(backup == null && failure in setOf("stop", "direct", "immediate"))
        if (target == "direct") require(failure == "stop")
        require(!disabled || id != "default" && !alwaysDirect)
        if (alwaysDirect)
            require(
                id != "default" &&
                    !paused &&
                    target == "direct" &&
                    items.all { it.kind == "windows" || it.kind == "android" }
            )
    }

    /** Передать все параметры маршрута в хранилище. */
    fun json() =
        obj(
                "id" to id,
                "name" to name,
                "items" to JSONArray(items.map { it.json() }),
                "target" to target,
                "failure" to failure,
                "paused" to paused,
                "alwaysDirect" to alwaysDirect,
                "disabled" to disabled,
                "protectUnknownApp" to protectUnknownApp,
            )
            .put("ref", ref)
            .put("backup", backup)

    /** Вернуть видимое название без реквизитов. */
    override fun toString() = name

    companion object {
        /** Создать общее назначение без условий. */
        fun rest(proxy: Boolean) =
            RouteGroup(
                "Остальной трафик",
                emptyList(),
                "default",
                if (proxy) "active" else "direct",
            )

        /** Загрузить и проверить запись из снимка настроек. */
        fun read(json: JSONObject) =
            with(json) {
                RouteGroup(
                    str("name"),
                    getJSONArray("items").readItems(ClientSettings.MAX_RULES) {
                        RouteMember(str("kind"), str("name"))
                    },
                    str("id"),
                    str("target"),
                    nullableText("ref"),
                    str("failure"),
                    nullableText("backup"),
                    flag("paused"),
                    flag("alwaysDirect"),
                    has("disabled") && flag("disabled"),
                    has("protectUnknownApp") && flag("protectUnknownApp"),
                )
            }
    }
}
