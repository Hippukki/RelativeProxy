// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Проверенная запись журнала VPN.
 *
 * @property utc Время события в UTC.
 * @property level Уровень важности.
 * @property event Код события.
 * @property fields Отфильтрованные параметры.
 * @property session Идентификатор подключения.
 * @property localDetail Пояснение только для экрана, без записи в файл и экспорт.
 */
internal data class LogRow(
    val utc: String,
    val level: Severity,
    val event: String,
    val fields: String,
    val session: String,
    val localDetail: String? = null,
) {
    /** Строка для файла журнала и экспорта. */
    val line: String
        get() =
            "$utc $level event=$event" +
                (if (fields.isEmpty()) "" else " $fields") +
                " session=$session"

    /** Поля для отображения, разбираемые при первом обращении. */
    private val values by lazy {
        buildMap {
            for (part in fields.split(' ')) {
                val key = part.substringBefore('=')
                if ('=' in part && key !in this) put(key, part.substringAfter('='))
            }
        }
    }

    /**
     * Получить значение поля по имени.
     *
     * @param key Имя параметра.
     * @return Первое значение или null при отсутствии поля.
     */
    fun field(key: String) = values[key]
}
