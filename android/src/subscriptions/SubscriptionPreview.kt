// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Результат проверки до любых изменений профилей.
 *
 * @property requiresDeviceId Поставщик запросил привязку устройства вместо списка серверов.
 */
internal class SubscriptionPreview(val requiresDeviceId: Boolean = false) {
    /** Строки предварительного просмотра в исходном порядке. */
    val items = mutableListOf<ImportItem>()

    /** Количество поддерживаемых записей. */
    val available
        get() = items.count { it.server != null }

    /** Срок действия в секундах Unix при наличии. */
    var expires: Long? = null
        private set

    /** Отправлено по данным провайдера в байтах. */
    var upload: Long? = null
        private set

    /** Получено по данным провайдера в байтах. */
    var download: Long? = null
        private set

    /** Размер пакета провайдера в байтах. */
    var total: Long? = null
        private set

    /** Прочитать только числовые показатели, не применяя команды провайдера. */
    fun readUsage(header: String?) {
        if (header.isNullOrBlank() || header.length > 1024) return
        for (item in header.split(';')) {
            val key = item.substringBefore('=').trim().lowercase()
            val value =
                item.substringAfter('=', "").trim().toLongOrNull()?.takeIf { it >= 0 } ?: continue
            when (key) {
                "upload" -> upload = value
                "download" -> download = value
                "total" -> total = value.takeIf { it > 0 }
                "expire" -> expires = value.takeIf { it in 1..253402300799L }
            }
        }
    }

    /** Не принимать усечённый список при превышении ограничений. */
    fun add(item: ImportItem) {
        if (items.size >= ClientSettings.MAX_CONNECTIONS)
            throw DisplayIssue("Слишком много серверов. Запросите сокращённый список у поставщика.")
        items += item
    }

    /** Проверить срок доступа и наличие подключений. */
    fun error(now: Long): String? =
        when {
            requiresDeviceId -> "Провайдер требует привязку устройства. Проверьте подписку вручную."
            expires?.let { it <= now } == true ->
                "Срок действия подписки истёк. Проверьте доступ у поставщика."
            items.isEmpty() -> "Пустой ответ. Повторите проверку позже."
            available == 0 -> "Нет совместимых серверов. Уточните формат подписки у поставщика."
            else -> null
        }
}
