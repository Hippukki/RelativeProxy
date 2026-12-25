// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray
import org.json.JSONObject

/**
 * Переиспользуемый список серверов с ограничением на узел или страну.
 *
 * @property name Название набора серверов.
 * @property members Разрешённые идентификаторы профилей.
 * @property id Постоянный ключ общей группы выходов.
 * @property pin Закреплённый профиль при ручном выборе.
 * @property country Единственная разрешённая страна при ограничении автовыбора.
 */
internal data class ServerPool(
    val name: String,
    val members: List<String>,
    val id: String = newId(),
    val pin: String? = null,
    val country: String? = null,
) {
    init {
        checkId(id)
        checkLabel(name, 80)
        require(
            members.size <= ClientSettings.MAX_CONNECTIONS &&
                members.distinct().size == members.size
        )
        members.forEach(::checkId)
        if (pin != null) require(pin in members && country == null)
        if (country != null) require(isCountry(country))
    }

    /** Сохранить состав группы и ограничения выбора. */
    fun json() =
        obj("id" to id, "name" to name, "members" to JSONArray(members))
            .put("pin", pin)
            .put("country", country)

    /** Вернуть видимое название без реквизитов. */
    override fun toString() = name

    companion object {
        /** Загрузить и проверить запись из снимка настроек. */
        fun read(json: JSONObject) =
            with(json) {
                ServerPool(
                    str("name"),
                    getJSONArray("members").strings(ClientSettings.MAX_CONNECTIONS),
                    str("id"),
                    nullableText("pin"),
                    nullableText("country"),
                )
            }
    }
}
