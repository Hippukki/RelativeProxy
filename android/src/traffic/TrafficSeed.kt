// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate

/**
 * История расчётного периода одного выхода.
 *
 * @property profile Постоянный идентификатор профиля.
 * @property period Первый день текущего периода.
 * @property used Сумма переданных и полученных байтов.
 * @property warned Признак уже отправленного предупреждения.
 * @property unavailable История повреждена или недоступна.
 */
internal data class TrafficSeed(
    val profile: String,
    var period: LocalDate,
    var used: Long = 0,
    var warned: Boolean = false,
    var unavailable: Boolean = false,
) {
    /**
     * Для профиля за период есть хотя бы одна запись. Используется только при показе локальной
     * истории.
     */
    var recorded = false

    /** Ключ однократного предупреждения, сохраняемый независимо от имени сервера. */
    val mark
        get() = "$profile/$period"
}
