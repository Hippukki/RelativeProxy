// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONObject

/**
 * Подключение устройства, независимое от позиции, страны и видимого названия.
 *
 * @property name Отображаемое название в пределах источника.
 * @property server Проверенные параметры подключения.
 * @property id Постоянный ключ подключения, не зависящий от позиции в списке.
 * @property slot Сохранённое место ручного профиля или ноль для внешнего источника.
 * @property source Идентификатор подписки при наличии.
 * @property country Двухбуквенный код заявленной страны либо отсутствие данных.
 * @property favorite Признак добавления профиля в избранное.
 * @property externalId Устойчивый ключ узла, если его предоставляет оператор.
 */
internal data class ConnectionRecord(
    val name: String,
    val server: ServerSpec,
    val id: String = newId(),
    val slot: Int = 0,
    val source: String? = null,
    val country: String? = null,
    val favorite: Boolean = false,
    val externalId: String? = null,
) {
    /** Признак профиля, созданного вручную. */
    val manual
        get() = source == null && slot > 0

    init {
        checkId(id)
        require(id !in setOf(ExitRoute.DIRECT, ExitRoute.BLOCK, ExitRoute.DEFAULT))
        checkLabel(name, if (manual) Profile.NAME_LIMIT else 128)
        require(slot in 0..BundleV1.PROFILE_LIMIT && (!manual || server.isProxy))
        if (source != null) {
            checkId(source)
            require(slot == 0)
        }
        if (country != null) require(isCountry(country))
        if (externalId != null) checkLabel(externalId, 256)
    }

    /** Подготовить запись для шифрования в хранилище. */
    fun json() =
        obj(
                "id" to id,
                "name" to name,
                "slot" to slot,
                "favorite" to favorite,
                "server" to server.json(),
            )
            .put("source", source)
            .put("country", country)
            .put("externalId", externalId)

    /** Вернуть видимое название без реквизитов. */
    override fun toString() = name

    companion object {
        /** Загрузить и проверить запись из снимка настроек. */
        fun read(j: JSONObject) =
            with(j) {
                require(nullableText("access") == null)
                ConnectionRecord(
                    str("name"),
                    ServerSpec.read(getJSONObject("server")),
                    str("id"),
                    get("slot") as Int,
                    nullableText("source"),
                    nullableText("country"),
                    flag("favorite"),
                    nullableText("externalId"),
                )
            }
    }
}
