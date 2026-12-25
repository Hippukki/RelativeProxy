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

    /** Последние рабочие назначения для ручного выбора и немедленной остановки. */
    private val lastWorking = mutableMapOf<String, String>()

    /** Момент следующей проверки каждого выхода в секундах Unix. */
    private val due = mutableMapOf<String, Long>()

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

    /** Серверы и при необходимости обычная сеть. */
    private val outputs =
        plan.servers.keys.toList() +
            if (plan.routes.any { it.allowDirect }) listOf(ExitRoute.DIRECT) else emptyList()

    /** Сбросить результаты прежнего интерфейса при сохранении выбора пользователя. */
    fun resetNetwork() {
        jobs.values.forEach { it.cancel(true) }
        jobs.clear()
        due.clear()
        readings.clear()
    }

    /** Проверить состояние выходов и опубликовать только фактический выбор ядра. */
    fun tick(today: java.time.LocalDate = java.time.LocalDate.now()): Status {
        val now = System.currentTimeMillis() / 1000
        val capped = traffic.blocked(today).toMutableSet()
        if (accountingUnavailable)
            capped.addAll(plan.settings.limits.filter { it.stop }.map { it.profile })
        for (id in capped.filter { it in allowed }) {
            control.select("cap-$id", ExitRoute.BLOCK)
            allowed.remove(id)
            readings.remove(id)
        }
        for (id in outputs) {
            val open = id == ExitRoute.DIRECT || !plan.expired(id, now) && id !in capped
            if (open != (id in allowed)) {
                if (id != ExitRoute.DIRECT)
                    control.select("cap-$id", if (open) "out-$id" else ExitRoute.BLOCK)
                if (open) {
                    allowed.add(id)
                    due.remove(id)
                } else allowed.remove(id)
                readings.remove(id)
            }
            val job = jobs[id]
            if (job != null && job.isDone) {
                jobs.remove(id)
                val result = job.get()
                if (open) {
                    readings[id] = result
                    due[id] = now + if (result.available) 20 else 8
                }
            }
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
                val old = selected[r.id]
                if (old != null) {
                    val stopped = chosen == ExitRoute.BLOCK
                    val text =
                        name +
                            " · " +
                            plan.describe(old) +
                            " → " +
                            plan.describe(chosen) +
                            ". " +
                            decision.reason +
                            (if (old != ExitRoute.BLOCK) " Уже открытая передача может прерваться."
                            else "")
                    journal.record(
                        if (stopped) Severity.WARNING else Severity.INFO,
                        if (stopped) "GroupStopped" else "GroupChanged",
                        "",
                        text,
                    )
                }
                if (chosen != ExitRoute.BLOCK) lastWorking[r.id] = chosen
                selected[r.id] = chosen
            }
        }
        outputs
            .filter { it in allowed && it !in jobs && (due[it] ?: 0) <= now }
            .sortedBy { due[it] ?: 0 }
            .take(4 - jobs.size)
            .forEach { id ->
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
            selected.toMap(),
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
