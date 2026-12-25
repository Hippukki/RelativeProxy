// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate
import java.time.temporal.ChronoUnit

/**
 * Расход групп за текущие сутки и дневная история каждого пакета.
 *
 * @property today Дата расчёта в локальном часовом поясе.
 */
internal class TrafficOverview(private val today: LocalDate) {
    /** Итоги дня, включая смену сервера внутри группы. */
    private val totals = mutableMapOf<String, Long>()

    /** Раздельные ряды от начала каждого расчётного периода. */
    private val series = mutableMapOf<String, MutableList<Long?>>()

    /**
     * Учесть запись, не копируя историю приложений в интерфейс.
     *
     * @param day Дата записи.
     * @param row Срез фактического расхода.
     * @param seed Пакет, в чей период попадает запись, если он задан.
     */
    fun add(day: LocalDate, row: TrafficRow, seed: TrafficSeed?) {
        val group = row.key.group
        if (day == today) totals[group] = Math.addExact(totals[group] ?: 0L, row.total)
        if (seed == null) return

        val values =
            series.getOrPut(seed.profile) {
                MutableList(ChronoUnit.DAYS.between(seed.period, today).toInt() + 1) { null }
            }
        val index = ChronoUnit.DAYS.between(seed.period, day).toInt()
        values[index] = Math.addExact(values[index] ?: 0L, row.total)
    }

    /**
     * Получить объём группы за сегодня.
     *
     * @param group Постоянный ключ маршрута.
     * @return Число байтов или отсутствие измерений.
     */
    fun total(group: String): Long? = totals[group]

    /**
     * Получить график одного пакета.
     *
     * @param profile Идентификатор профиля.
     * @return Дневные значения с пропусками либо пустой список без измерений.
     */
    fun days(profile: String): List<Long?> = series[profile].orEmpty()
}
