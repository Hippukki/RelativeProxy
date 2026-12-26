// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate

/**
 * Интервал выбранного пакета в сводке. Смена даты или ревизии сбрасывает сохранённые границы.
 *
 * @param limit Действующий лимит.
 * @property end Последняя дата показанной истории включительно.
 * @property revision Версия настроек во время отображения сводки.
 */
internal class TrafficPeriod(limit: TrafficLimit, val end: LocalDate, val revision: String) {
    /** Ключ подключения, выбранного в сводке. */
    val profile = limit.profile

    /** Начало периода по применённому тарифу. */
    val start = TrafficDates.period(end, limit.day)

    /** Не переносить границы в другой сеанс после применения отложенных изменений. */
    fun current(settings: ClientSettings, today: LocalDate) =
        revision == settings.revision && today == end
}
