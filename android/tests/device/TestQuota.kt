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

    /** Проверка работы ограничителя с заданной задержкой доступного сервера. */
    private val controller = ManagedRuntime(plan, ProbePort(), control, meter) { ExitReading(15) }

    /** Собрать тестовые правила без доступа к настройкам приложения. */
    private fun budgetSettings(): ClientSettings {
        val limit = TrafficLimit("paid", 70)
        return ClientSettings(
            activeId = "paid",
            connections =
                listOf(
                    ConnectionRecord(
                        "Прокси",
                        ServerSpec("https", "proxy.example", 443, "demo", "demo"),
                        "paid",
                        slot = 1,
                    )
                ),
            rest = RouteGroup.rest(false),
            groups =
                listOf(
                    RouteGroup("Работа", listOf(RouteMember("domain", "work.test")), "work"),
                    RouteGroup("Ещё", listOf(RouteMember("domain", "other.test")), "shared"),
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

    /** Дождаться применения разрешённого выхода после старта или смены периода. */
    fun awaitPaid(nextMonth: Boolean = false) {
        val day = if (nextMonth) today.plusMonths(1) else today
        val deadline = SystemClock.elapsedRealtime() + 6000
        while (SystemClock.elapsedRealtime() < deadline) {
            val current = controller.tick(day)
            if (current.selections["work"] == "paid") return
            Thread.sleep(50)
        }
        error("Paid selector did not become available")
    }

    /** Получить единственное предупреждение после нескольких передач. */
    fun awaitWarning() {
        check(warning.await(6, TimeUnit.SECONDS))
        check(meter.drain().sumOf { it.alerts.size } == 1)
    }

    /** Применить стоп только к общему платному выходу. */
    fun awaitLimit() {
        check(capped.await(6, TimeUnit.SECONDS))
        check(controller.tick(today).capped == setOf("paid"))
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
