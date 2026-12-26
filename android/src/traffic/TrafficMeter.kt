// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate
import java.util.WeakHashMap

/**
 * Обновить лимиты в памяти при получении данных, независимо от отрисовки и сохранения на диск.
 *
 * @property plan Состав запущенной сессии.
 * @param initial Начальное состояние периодов.
 * @param today Местная дата начала сеанса.
 */
internal class TrafficMeter(
    private val plan: SessionPlan,
    initial: List<TrafficSeed>,
    today: LocalDate,
) {
    /** Лимиты только для используемых профилей. */
    private val limits =
        plan.settings.limits.filter { it.profile in plan.servers }.associateBy { it.profile }

    /** Восстановленные объёмы и предупреждения каждого пакета. */
    private val budgets =
        initial.filter { it.profile in limits }.associateBy { it.profile }.toMutableMap()

    /** Новые значения до очередной записи в дневные файлы. */
    private val pending = mutableMapOf<LocalDate, TrafficDay>()

    /** Не продлевать хранение сетевых адресов после удаления потока из списка активных. */
    private val categories = WeakHashMap<TrafficFlow, TrafficKey>()

    init {
        for (limit in limits.values) {
            val current =
                budgets.getOrPut(limit.profile) {
                    TrafficSeed(
                        limit.profile,
                        TrafficDates.period(today, limit.day),
                        unavailable = true,
                    )
                }
            evaluate(current, limit, today, 0)
        }
    }

    /** Снять старое ограничение только после календарной границы, затем проверить новый порог. */
    private fun evaluate(
        seed: TrafficSeed,
        limit: TrafficLimit,
        date: LocalDate,
        bytes: Long,
    ): Boolean {
        val period = TrafficDates.period(date, limit.day)
        if (period.isAfter(seed.period)) {
            seed.period = period
            seed.used = 0
            seed.warned = false
            seed.unavailable = false
        }
        if (seed.unavailable) return false
        val before = seed.used
        seed.used = Math.addExact(seed.used, bytes)
        val warning = (limit.bytes * limit.warn + 99) / 100
        if (!seed.warned && seed.used >= warning) {
            seed.warned = true
            pending.getOrPut(date) { TrafficDay(date) }.alerts.add(seed.mark)
            return true
        }
        return limit.stop && before < limit.bytes && seed.used >= limit.bytes
    }

    /** Вернуть признак необходимости немедленной реакции контроллера на новый порог. */
    @Synchronized
    fun add(flow: TrafficFlow, up: Long, down: Long, date: LocalDate): Boolean {
        if (flow.exit == null || up == 0L && down == 0L) return false
        val key = categories.getOrPut(flow) { TrafficKey.classify(plan, flow) }
        val rows = pending.getOrPut(date) { TrafficDay(date) }.rows
        rows.getOrPut(key) { TrafficRow(key) }.add(up, down)
        val seed = budgets[key.profile] ?: return false
        return evaluate(seed, limits.getValue(key.profile), date, Math.addExact(up, down))
    }

    /**
     * Получить заблокированные подключения также при отсутствии новых передач.
     *
     * @param today Дата расчёта периода.
     * @param storageFailed Не удалось записать статистику в хранилище.
     * @param unavailable Получатель ключей, остановленных из-за ошибки учёта.
     * @return Все закрытые профили, включая исчерпанные пакеты.
     */
    @Synchronized
    fun blocked(
        today: LocalDate,
        storageFailed: Boolean = false,
        unavailable: MutableSet<String>? = null,
    ): Set<String> {
        val closed = mutableSetOf<String>()
        for (seed in budgets.values) {
            val limit = limits.getValue(seed.profile)
            evaluate(seed, limit, today, 0)
            if (!limit.stop) continue
            val failed = storageFailed || seed.unavailable
            if (failed) unavailable?.add(seed.profile)
            if (failed || seed.used >= limit.bytes) closed += seed.profile
        }
        return closed
    }

    /** Отдать новые значения для фонового сохранения вне обработки событий libbox. */
    @Synchronized fun drain(): List<TrafficDay> = pending.values.toList().also { pending.clear() }
}
