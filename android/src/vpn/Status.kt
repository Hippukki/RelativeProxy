// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Состояние VPN для главного экрана и системных уведомлений.
 *
 * @property running Признак работающей службы.
 * @property title Название этапа подключения.
 * @property ip Адрес выхода.
 * @property country Страна выхода.
 * @property delay Отображаемая задержка.
 * @property detail Пояснение к ошибке.
 */
data class Status(
    val running: Boolean = false,
    val title: String = "Отключено",
    val ip: String = "—",
    val country: String = "—",
    val delay: String = "—",
    val detail: String = "",
)
