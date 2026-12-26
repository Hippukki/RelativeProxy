// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.math.BigDecimal
import java.math.RoundingMode
import java.time.LocalDate
import java.time.YearMonth

/** Границы расчётного месяца и десятичные единицы тарифа. */
internal object TrafficDates {
    /** Рассчитать начало периода при любом выбранном дне от 1 до 31. */
    fun period(today: LocalDate, day: Int): LocalDate {
        require(day in 1..31)
        var month = YearMonth.from(today)
        if (today.dayOfMonth < minOf(day, month.lengthOfMonth())) month = month.minusMonths(1)
        return month.atDay(minOf(day, month.lengthOfMonth()))
    }

    /** Определить дату возобновления по дню тарифа даже после короткого месяца. */
    fun nextPeriod(today: LocalDate, day: Int): LocalDate {
        val next = YearMonth.from(period(today, day)).plusMonths(1)
        return next.atDay(minOf(day, next.lengthOfMonth()))
    }

    /** Не подменять отсутствие измерений нулём. */
    fun format(bytes: Long?): String {
        if (bytes == null) return "Нет данных"
        /** Округлить размер до заданного числа знаков в выбранных единицах. */
        fun amount(exponent: Int, digits: Int) =
            BigDecimal.valueOf(bytes, exponent)
                .setScale(digits, RoundingMode.HALF_UP)
                .stripTrailingZeros()
                .toPlainString()
                .replace('.', ',')
        return when {
            bytes < 1000 -> "$bytes Б"
            bytes < 1_000_000 -> amount(3, 1) + " КБ"
            bytes < 1_000_000_000 -> amount(6, 2) + " МБ"
            else -> amount(9, 3) + " ГБ"
        }
    }
}
