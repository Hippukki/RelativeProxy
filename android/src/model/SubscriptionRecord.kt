// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.net.URI
import org.json.JSONObject

/**
 * Источник серверов с временем последней попытки и успеха в секундах UTC.
 *
 * @property name Понятное имя поставщика или пакета.
 * @property url Личная ссылка поставщика. При переносе без доступа отсутствует.
 * @property id Постоянный идентификатор подписки.
 * @property auto Согласие на автоматическое обновление.
 * @property lastSuccess Время последнего принятого списка или ноль до первого успеха.
 * @property lastAttempt Время последнего обращения к поставщику или ноль до первой попытки.
 * @property result Безопасное описание результата без ответа провайдера и ссылки.
 * @property expires Время окончания доступа либо отсутствие данных.
 * @property upload Объём отправленных байтов по данным оператора.
 * @property download Объём полученных байтов по данным оператора.
 * @property total Размер пакета в байтах по данным оператора.
 * @property sendDeviceId Разрешение отправлять ID этой установки по сохранённой ссылке.
 */
internal data class SubscriptionRecord(
    val name: String,
    val url: String?,
    val id: String = newId(),
    val auto: Boolean = false,
    val lastSuccess: Long = 0,
    val lastAttempt: Long = 0,
    val result: String? = null,
    val expires: Long? = null,
    val upload: Long? = null,
    val download: Long? = null,
    val total: Long? = null,
    val sendDeviceId: Boolean = false,
) {
    init {
        checkId(id)
        checkLabel(name, 80)
        if (url == null) require(!auto && !sendDeviceId)
        else {
            val uri = URI(url)
            require(
                url.length <= 8192 &&
                    uri.scheme.equals("https", true) &&
                    uri.userInfo == null &&
                    !uri.host.isNullOrEmpty() &&
                    !uri.host.equals("localhost", true)
            )
        }
        require(
            lastSuccess >= 0 &&
                lastAttempt >= 0 &&
                listOfNotNull(upload, download, total, expires).all { it >= 0 }
        )
        if (expires != null) require(expires <= 253402300799L)
        if (result != null) checkLabel(result, 256)
    }

    /** Проверить срок доступа в секундах Unix UTC. */
    fun expired(now: Long) = expires != null && expires <= now

    /** Записать метаданные подписки перед шифрованием. */
    fun json() =
        obj(
                "id" to id,
                "name" to name,
                "auto" to auto,
                "sendDeviceId" to sendDeviceId,
                "lastSuccess" to lastSuccess,
                "lastAttempt" to lastAttempt,
            )
            .put("url", url)
            .put("result", result)
            .put("expires", expires)
            .put("upload", upload)
            .put("download", download)
            .put("total", total)

    /** Вернуть видимое название без реквизитов. */
    override fun toString() = name

    companion object {
        /** Загрузить и проверить запись из снимка настроек. */
        fun read(json: JSONObject) =
            with(json) {
                SubscriptionRecord(
                    str("name"),
                    nullableText("url"),
                    str("id"),
                    flag("auto"),
                    integer("lastSuccess"),
                    integer("lastAttempt"),
                    nullableText("result"),
                    optionalNumber("expires"),
                    optionalNumber("upload"),
                    optionalNumber("download"),
                    optionalNumber("total"),
                    has("sendDeviceId") && flag("sendDeviceId"),
                )
            }
    }
}
