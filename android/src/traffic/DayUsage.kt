// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate

/**
 * Измерения одного отфильтрованного дня. null сохраняет разрыв между измерениями.
 *
 * @property date День в местном часовом поясе устройства.
 * @property amount Измеренный объём либо null при отсутствии данных.
 */
internal data class DayUsage(val date: LocalDate, val amount: Usage?)

/**
 * Объём приёма и отправки без округления.
 *
 * @property down Получено байт.
 * @property up Отправлено байт.
 */
internal data class Usage(val down: Long, val up: Long) {
    val total = Math.addExact(down, up)

    /** Сложить направления с контролем переполнения. */
    operator fun plus(other: Usage) =
        Usage(Math.addExact(down, other.down), Math.addExact(up, other.up))
}

/** Вернуть сумму за дни с измерениями или null при отсутствии данных. */
internal fun List<DayUsage>.totals() = mapNotNull { it.amount }.reduceOrNull(Usage::plus)

/** Выбрать одно направление и, при необходимости, один профиль, сохраняя пропущенные дни. */
internal fun List<TrafficDay>.daily(direction: String, profile: String?): List<DayUsage> =
    map { day ->
        val filtered =
            day.rows.values.asSequence().filter {
                it.key.direction == direction && (profile == null || it.key.profile == profile)
            }
        DayUsage(day.day, filtered.map { Usage(it.down, it.up) }.reduceOrNull(Usage::plus))
    }
