// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.os.SystemClock
import io.nekohasekai.libbox.ConnectionEvents
import java.time.LocalDate
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

/** Проверка единого порога и остановки двух активных потоков на фактических событиях libbox. */
internal class TestQuota : AutoCloseable {
    /** Первые данные подписки поступили до открытия платной группы. */
    private val received = CountDownLatch(1)

    /** Пришёл итоговый объём закрытого соединения. */
    private val closed = CountDownLatch(1)

    /** Зафиксирован первый переход через порог предупреждения. */
    private val warning = CountDownLatch(1)

    /** Общий расход двух потоков достиг ограничения. */
    private val capped = CountDownLatch(1)

    /** Фиксированная точка отсчёта для имитации следующего месяца. */
    private val today = LocalDate.now()

    /** Два направления через один профиль с пакетом на 70 байтов. */
    private val plan = SessionPlan(budgetSettings())

    /** Счётчик нового периода без предыдущего расхода. */
    private val meter =
        TrafficMeter(plan, listOf(TrafficSeed("paid", TrafficDates.period(today, 1))), today)

    /** Получатель приращений всех потоков с общим оплачиваемым выходом. */
    private val tracker = ConnectionTracker { flow, up, down ->
        if (flow.exit == "paid" && meter.add(flow, up, down, today)) {
            if ("paid" in meter.blocked(today)) capped.countDown() else warning.countDown()
        }
    }

    /** Управление настоящими селекторами работающего libbox. */
    val control = EngineControl(receive = ::observe)

    /**
     * Управляемые часы позволяют дождаться следующей пробы без реальной смены времени устройства.
     */
    private var now = System.currentTimeMillis() / 1000

    /** Доступность основного сервера для двух независимых групп. */
    @Volatile private var primary = true

    /** B отвечает при отказе A. В строгом режиме автоматический переход на B запрещён. */
    private val controller =
        ManagedRuntime(plan, ProbePort(), control, meter) { tag ->
            val delay =
                when (tag) {
                    "cap-a" -> if (primary) 42 else 0
                    "cap-b" -> if (primary) 0 else 15
                    else -> 20
                }
            ExitReading(delay)
        }

    /** Собрать тестовые правила без доступа к настройкам приложения. */
    private fun budgetSettings(): ClientSettings {
        val limit = TrafficLimit("paid", 70)
        return ClientSettings(
            activeId = "paid",
            connections =
                listOf(
                    ConnectionRecord("A", ServerSpec("hysteria2", "a.example", 443, "demo"), "a"),
                    ConnectionRecord("B", ServerSpec("hysteria2", "b.example", 443, "demo"), "b"),
                    ConnectionRecord(
                        "Прокси",
                        ServerSpec("https", "proxy.example", 443, "demo", "demo"),
                        "paid",
                        slot = 1,
                    ),
                ),
            pools = listOf(ServerPool("VPN", listOf("a", "b"), "pool")),
            rest = RouteGroup.rest(false),
            groups =
                listOf(
                    RouteGroup("Работа", listOf(RouteMember("domain", "work.test")), "work"),
                    RouteGroup("Ещё", listOf(RouteMember("domain", "other.test")), "shared"),
                    RouteGroup(
                        "Видео",
                        listOf(RouteMember("domain", "googlevideo.com")),
                        "video",
                        "pool",
                        "pool",
                        failure = "immediate",
                    ),
                    RouteGroup(
                        "С резервом",
                        listOf(RouteMember("domain", "fallback.test")),
                        "reserve",
                        "profile",
                        "a",
                        failure = "backup",
                        backup = "paid",
                    ),
                ),
            limits = listOf(limit),
        )
    }

    /** Проверить, что финальное событие содержит фактический объём в обоих направлениях. */
    private fun observe(batch: ConnectionEvents) {
        if (batch.reset) received.countDown()
        tracker.consume(batch)
        val events = batch.iterator()
        while (events.hasNext()) {
            val event = events.next()
            val flow = event.connection ?: continue
            if (
                flow.outbound == "out-paid" &&
                    event.closedAt > 0 &&
                    flow.uplinkTotal > 0 &&
                    flow.downlinkTotal > 0
            )
                closed.countDown()
        }
    }

    /** Запустить наблюдение до первых команд селекторам. */
    fun connect() {
        control.connect()
        check(received.await(6, TimeUnit.SECONDS))
    }

    /** Подождать применения всех нужных решений без подмены фактического состояния ядра. */
    private fun awaitState(day: LocalDate, ready: (Status) -> Boolean): Status {
        val deadline = SystemClock.elapsedRealtime() + 6000
        while (SystemClock.elapsedRealtime() < deadline) {
            val current = controller.tick(day, now)
            if (ready(current)) return current
            Thread.sleep(50)
        }
        error("Selectors did not reach the expected state")
    }

    /** Проверить открытие оплачиваемых правил после запуска и в новом периоде. */
    fun awaitPaid(nextMonth: Boolean = false) {
        val day = if (nextMonth) today.plusMonths(1) else today
        awaitState(day) { state ->
            val selected = state.selections
            selected["work"] == "paid" &&
                selected["shared"] == "paid" &&
                selected["video"] == "a" &&
                selected["reserve"] == "a"
        }
    }

    /** Потеря A останавливает строгую группу, но включает явно разрешённый резерв у другой. */
    fun failPrimary() {
        primary = false
        now += 60
        val current =
            awaitState(today) {
                it.checks["b"]?.available == true &&
                    it.selections["video"] == ExitRoute.BLOCK &&
                    it.selections["reserve"] == "paid"
            }
        check(current.decisionFor(plan.settings, "video")?.selected == ExitRoute.BLOCK)
        check(current.selections["work"] == "paid")
    }

    /**
     * У обеих групп восстанавливается VPN, все потребители исчерпанного прокси остаются закрыты.
     */
    fun recoverPrimary() {
        primary = true
        now += 60
        val current =
            awaitState(today) { it.selections["video"] == "a" && it.selections["reserve"] == "a" }
        check(current.capped == setOf("paid"))
        check(
            current.selections["work"] == ExitRoute.BLOCK &&
                current.selections["shared"] == ExitRoute.BLOCK
        )
    }

    /** Получить единственное предупреждение после нескольких передач. */
    fun awaitWarning() {
        check(warning.await(6, TimeUnit.SECONDS))
        check(meter.drain().sumOf { it.alerts.size } == 1)
    }

    /** Применить стоп только к общему платному выходу. */
    fun awaitLimit() {
        check(capped.await(6, TimeUnit.SECONDS))
        val current = controller.tick(today, now)
        check(current.capped == setOf("paid"))
        check(current.decisionFor(plan.settings, "reserve")?.limitedProfile == "paid")
        check(current.decisionFor(plan.settings, "video")?.limitedProfile == null)
    }

    /** Проверить закрытие в статистике и последний подтверждённый выход рабочего домена. */
    fun awaitClosed() {
        check(closed.await(5, TimeUnit.SECONDS))
        check(tracker.last("work.test", null)?.exit == "paid")
    }

    /** Остановить пробы перед закрытием управляющего канала. */
    override fun close() {
        controller.close()
        control.close()
    }
}
