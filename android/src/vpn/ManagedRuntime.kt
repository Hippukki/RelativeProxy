// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.util.concurrent.Executors
import java.util.concurrent.Future

/**
 * Последовательное применение результатов независимых сетевых проверок одного VPN.
 *
 * @property plan Состав активных назначений.
 * @property probe Параметры локального входа текущего запуска.
 * @property control Канал переключения серверов.
 * @property traffic Счётчик всех использующих выход групп.
 * @property measure Проверка доступности конкретного выхода.
 */
internal class ManagedRuntime(
    private val plan: SessionPlan,
    private val probe: ProbePort,
    private val control: EngineControl,
    private val traffic: TrafficMeter,
    private val measure: (String) -> ExitReading = { tag -> ExitReading.measure(probe, tag) },
) : AutoCloseable {
    /** Фоновые измерения с ограниченной параллельностью. */
    private val executor = Executors.newFixedThreadPool(4)

    /** Результаты текущей сети, независимые от порядка ответов. */
    private val readings = mutableMapOf<String, ExitReading>()

    /** Только подтверждённые смены направлений. */
    private val selected = mutableMapOf<String, String>()

    /** Только завершённые решения, без временной блокировки на время первой пробы. */
    private val confirmed = mutableMapOf<String, String>()

    /** Последние рабочие назначения для ручного выбора и немедленной остановки. */
    private val lastWorking = mutableMapOf<String, String>()

    /** Общее расписание первичных и повторных измерений. */
    private val schedule = ProbeSchedule(plan)

    /** Незавершённые проверки, отменяемые при смене сети. */
    private val jobs = mutableMapOf<String, Future<ExitReading>>()

    /** Выходы, доступные с учётом срока подписки и лимита. */
    private val allowed = mutableSetOf<String>()

    /** При потере счётчика не продолжать расход защищённых пакетов. */
    private var accountingUnavailable = false

    /** Блокировать платные направления, для которых утрачена возможность наблюдения. */
    fun stopMetered() {
        accountingUnavailable = true
    }

    /** Отделить начальное ожидание ответа от настоящего отказа и восстановления в журнале. */
    private fun publishDecision(id: String, name: String, decision: RouteDecision) {
        if (decision.pending) {
            confirmed.remove(id)
            return
        }
        val chosen = decision.selected
        val old = confirmed.put(id, chosen)
        val stopped = chosen == ExitRoute.BLOCK
        if (old == chosen || old == null && !stopped) return
        val origin = old?.let(plan::describe) ?: "Первичная проверка"
        val interrupted = old != null && old != ExitRoute.BLOCK
        val text =
            name +
                " · " +
                origin +
                " → " +
                plan.describe(chosen) +
                ". " +
                decision.reason +
                if (interrupted) " Уже открытая передача может прерваться." else ""
        journal.record(
            if (stopped) Severity.WARNING else Severity.INFO,
            if (stopped) "GroupStopped" else "GroupChanged",
            "",
            text,
        )
    }

    /** Сбросить результаты прежнего интерфейса при сохранении выбора пользователя. */
    fun resetNetwork() {
        jobs.values.forEach { it.cancel(true) }
        jobs.clear()
        schedule.clear()
        readings.clear()
    }

    /** Проверить состояние выходов и опубликовать только фактический выбор ядра. */
    fun tick(today: java.time.LocalDate = java.time.LocalDate.now()): Status {
        val now = System.currentTimeMillis() / 1000
        val capped = traffic.blocked(today).toMutableSet()
        if (accountingUnavailable)
            capped.addAll(plan.settings.limits.filter { it.stop }.map { it.profile })
        fun permitted(id: String) =
            id == ExitRoute.DIRECT || !plan.expired(id, now) && id !in capped
        for (id in allowed.filterNot(::permitted)) {
            control.select("cap-$id", ExitRoute.BLOCK)
            allowed.remove(id)
            readings.remove(id)
            schedule.forget(id)
            jobs.remove(id)?.cancel(true)
        }
        for (id in jobs.filterValues { it.isDone }.keys) {
            val result = jobs.remove(id)?.get() ?: continue
            if (id !in allowed) continue
            readings[id] = result
            schedule.complete(id, result.available, now)
        }
        val latency = readings.mapValues { it.value.milliseconds }
        val countries = readings.mapValues { it.value.country }
        var checking = false
        val failed = mutableListOf<String>()
        for (r in plan.routes) {
            val decision = plan.choose(r, latency, lastWorking[r.id], capped, now, countries)
            val chosen = decision.selected
            val name = plan.groups.single { it.id == r.id }.name
            if (decision.pending || chosen == ExitRoute.DIRECT && chosen !in readings)
                checking = true
            else if (
                chosen == ExitRoute.BLOCK ||
                    chosen == ExitRoute.DIRECT && readings[chosen]?.available == false
            )
                failed += name
            if (selected[r.id] != chosen) {
                val target =
                    if (chosen == ExitRoute.DIRECT || chosen == ExitRoute.BLOCK) chosen
                    else "cap-$chosen"
                control.select(r.tag, target)
                if (chosen != ExitRoute.BLOCK) lastWorking[r.id] = chosen
                selected[r.id] = chosen
            }
            publishDecision(r.id, name, decision)
        }
        for (id in
            schedule.take(now, 4 - jobs.size, lastWorking.values, ::permitted, jobs::containsKey)) {
            if (allowed.add(id) && id != ExitRoute.DIRECT) control.select("cap-$id", "out-$id")
            jobs[id] =
                executor.submit<ExitReading> {
                    measure(if (id == ExitRoute.DIRECT) id else "cap-$id")
                }
        }
        val current = readings[selected.values.distinct().singleOrNull()]
        val title =
            when {
                failed.isNotEmpty() -> "Часть маршрутов недоступна"
                checking -> "Проверка выходов…"
                else -> "Подключено"
            }
        return Status(
            true,
            title,
            current?.ip ?: "—",
            current?.country,
            if (current?.available == true) "${current.milliseconds} мс" else "—",
            if (failed.isNotEmpty())
                failed.joinToString() + " · Откройте «Маршруты», чтобы проверить выход."
            else "",
            confirmed.toMap(),
            readings.toMap(),
            capped,
        )
    }

    /** Прервать оставшиеся измерения перед закрытием службы. */
    override fun close() {
        resetNetwork()
        executor.shutdownNow()
        for (r in plan.routes) runCatching { control.select(r.tag, ExitRoute.BLOCK) }
    }
}
