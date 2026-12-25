// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate
import java.time.YearMonth
import java.util.Locale

/** Границы расчётного месяца и десятичные единицы тарифа. */
internal object TrafficDates {
    /** Рассчитать начало периода при любом выбранном дне от 1 до 31. */
    fun period(today: LocalDate, day: Int): LocalDate {
        require(day in 1..31)
        var month = YearMonth.from(today)
        if (today.dayOfMonth < minOf(day, month.lengthOfMonth())) month = month.minusMonths(1)
        return month.atDay(minOf(day, month.lengthOfMonth()))
    }

    /** Не подменять отсутствие измерений нулём. */
    fun format(bytes: Long?): String {
        if (bytes == null) return "Нет данных"
        val ru = Locale.forLanguageTag("ru")
        return when {
            bytes < 1000 -> "$bytes Б"
            bytes < 1_000_000 -> String.format(ru, "%.1f КБ", bytes / 1000.0)
            bytes < 1_000_000_000 -> String.format(ru, "%.2f МБ", bytes / 1e6)
            else -> String.format(ru, "%.3f ГБ", bytes / 1e9)
        }
    }
}
