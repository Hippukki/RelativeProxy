// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray
import org.json.JSONObject

/**
 * Разрешённый список серверов. Ручной выбор внутри страны сохраняет её ограничение.
 *
 * @property name Название набора серверов.
 * @property members Разрешённые идентификаторы профилей.
 * @property id Постоянный ключ общей группы выходов.
 * @property pin Закреплённый профиль при ручном выборе.
 * @property country Единственная разрешённая страна, в том числе для ручного выбора и резерва.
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
        if (pin != null) require(pin in members)
        if (country != null) require(isCountry(country))
    }

    /**
     * Старый клиент допускает либо страну, либо закрепление. Для него оставляем только выбранный
     * сервер и проверку страны. Полный состав нужен для возврата к автовыбору в новом клиенте.
     */
    fun json(): JSONObject {
        val fixed = pin != null && country != null
        return obj(
                "id" to id,
                "name" to name,
                "members" to JSONArray(if (fixed) listOf(pin) else members),
            )
            .put("pin", if (fixed) null else pin)
            .put("country", country)
            .apply { if (fixed) put("autoMembers", JSONArray(members)) }
    }

    /** Вернуть видимое название без реквизитов. */
    override fun toString() = name

    companion object {
        /** Загрузить и проверить запись из снимка настроек. */
        fun read(json: JSONObject) =
            with(json) {
                val members = getJSONArray("members").strings(ClientSettings.MAX_CONNECTIONS)
                val pin = nullableText("pin")
                val country = nullableText("country")
                if (has("autoMembers")) {
                    require(country != null && pin == null && members.size == 1)
                    val all = getJSONArray("autoMembers").strings(ClientSettings.MAX_CONNECTIONS)
                    ServerPool(str("name"), all, str("id"), members.single(), country)
                } else {
                    require(pin == null || country == null)
                    ServerPool(str("name"), members, str("id"), pin, country)
                }
            }
    }
}
