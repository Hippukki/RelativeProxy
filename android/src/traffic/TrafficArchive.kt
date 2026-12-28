// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate

/**
 * Отдельное от настроек хранилище срезов статистики устройства.
 *
 * @property read Загрузка проверяемого файла дня после расшифровки.
 * @property write Атомарная запись сведений за один день.
 */
internal class TrafficArchive(
    private val read: (LocalDate) -> ByteArray?,
    private val write: (LocalDate, ByteArray) -> Unit,
) {
    /** Использованные в этом процессе агрегаты по дням. */
    private val days = mutableMapOf<LocalDate, TrafficDay>()

    /** Дни, требующие повторной записи после ошибки хранилища. */
    private val pending = mutableSetOf<LocalDate>()

    /** Рассчитать прогноз без записи. До повторного сохранения дня архив ненадёжен. */
    @Synchronized
    fun restrictions(
        settings: ClientSettings,
        today: LocalDate = LocalDate.now(),
    ): TrafficRestrictions {
        val limits = settings.limits.filter { it.stop }.associateBy { it.profile }
        val seeds = seed(limits.values.toList(), today)
        return TrafficRestrictions.calculate(seeds, limits, pending.isNotEmpty())
    }

    /** Отличить отсутствие файла от повреждённой записи. */
    private fun get(day: LocalDate) =
        days.getOrPut(day) {
            val bytes = read(day) ?: return@getOrPut TrafficDay(day)
            try {
                TrafficDay.parse(bytes, day)
            } finally {
                bytes.fill(0)
            }
        }

    /** Сохранить только новые приращения. Кеш удерживает их и при временном отказе диска. */
    @Synchronized
    fun add(packet: TrafficDay) {
        get(packet.day).merge(packet)
        pending.add(packet.day)
        flush()
    }

    /** Повторить неудавшиеся записи, не удваивая данные. */
    @Synchronized
    fun flush() {
        for (date in pending.toList()) {
            val bytes = get(date).bytes()
            try {
                write(date, bytes)
                pending.remove(date)
            } finally {
                bytes.fill(0)
            }
        }
    }

    /** Вернуть независимый снимок от первого по последний день включительно. */
    @Synchronized
    fun range(start: LocalDate, end: LocalDate): List<TrafficDay> =
        generateSequence(start) { it.plusDays(1) }
            .takeWhile { !it.isAfter(end) }
            .map { day -> TrafficDay(day).apply { merge(get(day)) } }
            .toList()

    /**
     * Проверить запись перед открытием защищённого пакета. Обычный просмотр использует только seed.
     */
    fun prepare(limits: List<TrafficLimit>, today: LocalDate): List<TrafficSeed> {
        val seeds = seed(limits, today)
        if (limits.any { it.stop })
            try {
                add(TrafficDay(today))
            } catch (_: Exception) {
                seeds.forEach { it.unavailable = true }
            }
        return seeds
    }

    /**
     * Восстановить суммы и отметки в единственном проходе по нужному периоду.
     *
     * @param limits Настроенные ограничения.
     * @param today Текущая местная дата.
     * @param overview Необязательная пустая сводка для показа расхода за ту же дату.
     * @return Состояния пакетов в исходном порядке.
     */
    @Synchronized
    fun seed(
        limits: List<TrafficLimit>,
        today: LocalDate,
        overview: TrafficOverview? = null,
    ): List<TrafficSeed> {
        val seeds = limits.map { TrafficSeed(it.profile, TrafficDates.period(today, it.day)) }
        val map = seeds.associateBy { it.profile }
        val markers = seeds.associateBy { it.mark }
        if (seeds.isEmpty() && overview == null) return emptyList()
        var day = seeds.minOfOrNull { it.period } ?: today
        while (!day.isAfter(today)) {
            try {
                val current = get(day)
                for (row in current.rows.values) {
                    val seed = map[row.key.profile]?.takeUnless { day.isBefore(it.period) }
                    if (seed != null) {
                        seed.recorded = true
                        seed.used = Math.addExact(seed.used, row.total)
                    }
                    overview?.add(day, row, seed)
                }
                current.alerts.forEach { markers[it]?.warned = true }
            } catch (_: Exception) {
                seeds.filter { !day.isBefore(it.period) }.forEach { it.unavailable = true }
            }
            day = day.plusDays(1)
        }
        return seeds
    }
}
