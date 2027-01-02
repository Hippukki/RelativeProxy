// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.ZoneId
import org.junit.Test

/** Форматирование UI не меняет исходные поля, время UTC и строки экспорта. */
class JournalPresentationTest {
    /** Даём время на телефоне даже при переходе через полночь, исходная строка не меняется. */
    @Test
    fun localClockAndExport() {
        val row = LogRow(
            "2026-12-31 23:12:34.987Z", Severity.ERROR, "Timeout",
            "phase=open target=test.example:443 route=proxy network=tcp age=2s", "flow",
        )
        val zone = ZoneId.of("Europe/Amsterdam")
        val original = row.line
        check(row.localTime(zone) == "01.01 · 00:12:34")
        check(row.localTime(zone, precise = true).startsWith("01.01.2027 00:12:34.987 "))
        check(row.copy(utc = "unknown").localTime(zone) == "unknown")
        check("test.example:443" in row.summary() && "flow" !in row.summary())
        val facts = row.properties().toMap()
        check(facts["Этап"] == "Установка соединения" && facts["Маршрут"] == "Прокси")
        check(facts["Транспорт"] == "TCP" && "Домен" !in facts)
        check(original == row.line && original.startsWith(row.utc))
    }

    /** Не подменять отсутствие контекста кодом сеанса или вымышленным маршрутом. */
    @Test
    fun partialEvents() {
        val record = LogRow("utc", Severity.ERROR, "Failed", "", "abc")
        check(record.summary().isEmpty() && record.properties().isEmpty())
        val dns = record.copy(fields = "cause=Dns phase=resolve domain=a.example query=AAAA")
        check("DNS" in dns.summary() && "адрес" in dns.summary())
        check(dns.properties().toMap()["Запрос DNS"] == "AAAA")
        val local = record.copy(localDetail = "Личная группа")
        check(local.summary() == "Личная группа" && "Личная" !in local.line)
    }

    /** Объяснить последствия порога без раскрытия данных конкретного сеанса. */
    @Test
    fun notificationPrivacyAndLimits() {
        val status = Status(
            running = true,
            detail = "Личная группа",
            decisions = mapOf("local" to RouteDecision(ExitRoute.BLOCK, "secret")),
        )
        val message = checkNotNull(status.notificationDetail())
        check("Личная" !in message && "secret" !in message && "local" !in message && "1" in message)
        check(Status().notificationDetail() == null)
        val limit = TrafficLimit("private", 500_000, warn = 85)
        check("85%" in limit.warningText() && "приостанавливается" in limit.warningText())
        check("выключена" in limit.copy(stop = false).warningText())
        check("private" !in limit.warningText())
    }
}
