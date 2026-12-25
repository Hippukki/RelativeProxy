// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Полученный ответ на предоставленном ядром выходе. Не записывается в журнал.
 *
 * @property domain Имя хоста без пути.
 * @property app Имя пакета при наличии.
 * @property group Фактическая группа.
 * @property exit Подключение, предоставившее ответ.
 * @property time Время ответа в секундах Unix.
 */
internal data class RouteObservation(
    val domain: String?,
    val app: String?,
    val group: String,
    val exit: String,
    val time: Long = System.currentTimeMillis() / 1000,
)
