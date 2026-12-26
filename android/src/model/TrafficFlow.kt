// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Признаки соединения от сетевого ядра без исходного URL и реквизитов.
 *
 * @property group Ключ группы селектора.
 * @property exit Фактическое подключение или прямой выход.
 * @property domain Распознанное имя сайта для кратковременного просмотра.
 * @property app Пакет приложения при однозначном определении владельца.
 * @property service Признак внутренней проверки или служебного потока.
 */
internal class TrafficFlow(
    val group: String?,
    val exit: String?,
    val domain: String?,
    val app: String?,
    val service: Boolean,
) {
    /** Уже учтённые отправленные байты. */
    var up = 0L

    /** Уже учтённые полученные байты. */
    var down = 0L
}
