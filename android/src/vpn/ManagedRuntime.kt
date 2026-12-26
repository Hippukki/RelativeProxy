// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate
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
    /** Число одновременных измерений и размер пула исполнителей. */
    private val concurrency = 4

    /** Фоновые измерения с ограниченной параллельностью. */
    private val executor = Executors.newFixedThreadPool(concurrency)

    /** Результаты текущей сети, независимые от порядка ответов. */
    private val readings = mutableMapOf<String, ExitReading>()

    /** Только подтверждённые смены направлений. */
    private val selected = mutableMapOf<String, String>()

    /** Только завершённые решения, без временной блокировки на время первой пробы. */
    private val confirmed = mutableMapOf<String, RouteDecision>()

    /** Последние рабочие назначения для ручного выбора и немедленной остановки. */
    private val lastWorking = mutableMapOf<String, String>()

    /** Общее расписание первичных и повторных измерений. */
    private val schedule = ProbeSchedule(plan)

    /** Незавершённые проверки, отменяемые при смене сети. */
    private val jobs = mutableMapOf<String, Future<ExitReading>>()

    /** Запрос страны отделён от измерений серверов и не меняет выбор маршрута. */
    private var originProbe: Future<String?>? = null

    /** В памяти сеанса остаётся только код страны. */
    private var originCountry: String? = null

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
        val old = confirmed.put(id, decision)?.selected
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
        originProbe?.cancel(true)
        originProbe = null
        originCountry = null
        schedule.clear()
        readings.clear()
    }

    /**
     * Закрыть запрещённые выходы до обработки результатов проб и применения новых назначений.
     *
     * @param today Местная дата для начала нового расчётного периода.
     * @param now Время решения и планирования следующих проверок в секундах Unix.
     * @return Состояние после подтверждения маршрутов ядром.
     */
    fun tick(
        today: LocalDate = LocalDate.now(),
        now: Long = System.currentTimeMillis() / 1000,
    ): Status {
        val unavailable = mutableSetOf<String>()
        val capped = traffic.blocked(today, accountingUnavailable, unavailable)
        /** Ограничить проверки действующими профилями с доступным остатком. */
        fun permitted(id: String) =
            id == ExitRoute.DIRECT || !plan.expired(id, now) && id !in capped

        closeDenied(::permitted)
        collectReadings(now)
        val state = updateRoutes(now, capped, unavailable)
        startProbes(now, ::permitted)
        return state
    }

    /** Отозвать разрешение сразу у всех групп и отменить пробы закрытых выходов. */
    private fun closeDenied(permitted: (String) -> Boolean) {
        for (id in allowed.filterNot(permitted)) {
            control.select(ExitRoute.selectionTag(id), ExitRoute.BLOCK)
            allowed.remove(id)
            readings.remove(id)
            schedule.forget(id)
            jobs.remove(id)?.cancel(true)
        }
    }

    /** Учесть только завершённые проверки, не задерживая остальные группы. */
    private fun collectReadings(now: Long) {
        originProbe?.takeIf { it.isDone }?.let {
            originCountry = runCatching { it.get() }.getOrNull()
            originProbe = null
        }
        for (id in jobs.filterValues { it.isDone }.keys) {
            val result = jobs.remove(id)?.get() ?: continue
            if (id !in allowed) continue
            readings[id] = result
            schedule.complete(id, result.available, now)
        }
    }

    /** Запустить разрешённые проверки в пределах числа свободных исполнителей. */
    private fun startProbes(now: Long, permitted: (String) -> Boolean) {
        if (jobs.size < concurrency && schedule.takeOrigin(confirmed.values.any { it.selected in plan.servers })) {
            originProbe = executor.submit<String?> {
                measure(ORIGIN_PROBE).takeIf { it.available }?.country
            }
        }
        val capacity = concurrency - jobs.size - if (originProbe == null) 0 else 1
        for (id in schedule.take(now, capacity, lastWorking.values, permitted, jobs::containsKey)) {
            val tag = ExitRoute.selectionTag(id)
            if (allowed.add(id) && id != ExitRoute.DIRECT)
                control.select(tag, ExitRoute.OUTBOUND_PREFIX + id)
            jobs[id] = executor.submit<ExitReading> { measure(tag) }
        }
    }

    /** Применить назначения по одному снимку задержек и подтверждённых стран. */
    private fun updateRoutes(now: Long, capped: Set<String>, unavailable: Set<String>): Status {
        val latency = readings.mapValues { it.value.milliseconds }
        val countries = readings.mapValues { it.value.country }
        var checking = false
        val failed = mutableListOf<String>()
        val direct = readings[ExitRoute.DIRECT]
        for (route in plan.routes) {
            val decision =
                plan
                    .choose(route, latency, lastWorking[route.id], capped, now, countries)
                    .withAccounting(unavailable)
            val chosen = decision.selected
            val name = plan.groupsById.getValue(route.id).name
            applyRoute(route, chosen)
            publishDecision(route.id, name, decision)
            when {
                decision.pending -> checking = true
                chosen == ExitRoute.BLOCK -> failed += name
                chosen == ExitRoute.DIRECT && direct == null -> checking = true
                chosen == ExitRoute.DIRECT && direct?.available == false -> failed += name
            }
        }
        return status(failed, checking, capped, unavailable)
    }

    /** Запомнить смену выхода только после ответа ядра. */
    private fun applyRoute(route: ExitRoute, chosen: String) {
        if (selected[route.id] == chosen) return
        control.select(route.tag, ExitRoute.selectionTag(chosen))
        if (chosen != ExitRoute.BLOCK) lastWorking[route.id] = chosen
        selected[route.id] = chosen
    }

    /** Показать общий IP только при совпадении выходов. Отказ важнее первичной проверки. */
    private fun status(
        failed: List<String>,
        checking: Boolean,
        capped: Set<String>,
        unavailable: Set<String>,
    ): Status {
        val current = readings[selected.values.distinct().singleOrNull()]
        val title =
            when {
                failed.isNotEmpty() -> "Часть маршрутов недоступна"
                checking -> "Проверка выходов…"
                else -> "Подключено"
            }
        return Status(
            running = true,
            title = title,
            ip = current?.ip ?: "—",
            countryCode = current?.country,
            delay = if (current?.available == true) "${current.milliseconds} мс" else "—",
            detail =
                if (failed.isEmpty()) "" else failed.joinToString() + " · нет доступного выхода",
            decisions = confirmed.toMap(),
            revision = plan.settings.revision,
            checks = readings.toMap(),
            originCountry = originCountry,
            capped = capped,
            unavailable = unavailable,
        )
    }

    /** Прервать оставшиеся измерения перед закрытием службы. */
    override fun close() {
        resetNetwork()
        executor.shutdownNow()
        for (route in plan.routes) runCatching { control.select(route.tag, ExitRoute.BLOCK) }
    }
}
