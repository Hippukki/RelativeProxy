// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.file.Files

/**
 * Экспортировать обе части журнала в память.
 *
 * @return Текст отчёта в UTF-8.
 */
private fun EventJournal.snapshot(): String =
    ByteArrayOutputStream().use { out ->
        export(out)
        out.toString("UTF-8")
    }

/** Проверить фильтрацию, привязку ошибок, ротацию и экспорт журнала. */
fun checkJournal() {
    val directory = Files.createTempDirectory("relative-proxy-journal-").toFile()
    try {
        val log = EventJournal(directory)
        val engine = EngineEvents(log)
        writeJournalSamples(log, engine)
        checkEventFields(log)
        check(directory.listFiles()!!.size == 1)
        checkManagedEvents(log, engine)
        checkRotation(directory)
    } finally {
        directory.deleteRecursively()
    }
    println("Journal levels, redaction, flow correlation, rotation and export passed")
}

/** Записать события начала сеанса, запросов и отказов с вымышленными реквизитами. */
private fun writeJournalSamples(log: EventJournal, engine: EngineEvents) {
    log.info("AppStart")
    log.info("AppStart", "password=leak")
    log.info("AppStart", "domain=safe.example\nINJECTED")
    log.startSession()
    log.routing("https", Rules(true, listOf(Rule("domain", "private.example", false))), 4, 8443)
    val session = log.entries().first().session
    check(log.entries().last().session != session)
    engine.observe(5, "DEBUG[0001] router: password=leak")
    engine.observe(
        4,
        "INFO[0001] [123 0ms] inbound/tun[tun-in]: inbound connection to 198.18.0.2:443",
    )
    engine.observe(
        4,
        "INFO[0001] [123 1ms] outbound/http[upstream]: outbound connection to web.example:443",
    )
    check(log.entries().size == 3)
    val reject =
        "connection: open connection to web.example:443 using outbound/http[upstream]: unexpected status: 502"
    engine.observe(
        2,
        "\u001b[31mERROR\u001b[0m[0001] [123 50ms] $reject Proxy-Authorization: Basic leak",
    )
    engine.observe(2, "ERROR[0001] [123 51ms] $reject")
    engine.observe(
        2,
        "ERROR[0001] [234 12.0s] connection: open connection to [2001:db8::1]:443 using outbound/http[upstream]: i/o timeout",
    )
    engine.observe(
        2,
        "ERROR[0001] [235 99ms] dns: exchange failed for lookup.example. IN AAAA: unexpected status: 403",
    )
    engine.observe(3, "WARN[0001] text containing cookie=leak https://private.example/path")
    engine.observe(
        2,
        "ERROR[0001] [236 1ms] connection: open connection to user:leak@private.example:443 using outbound/http[upstream]: denied",
    )
    log.error("ProbeFailed", java.net.SocketTimeoutException("leak"))
    engine.totals(115, 243)
}

/** Проверить привязку ошибок к соединениям, классификацию и очистку конфиденциальных полей. */
private fun checkEventFields(log: EventJournal) {
    val responses = log.entries().filter { it.event == "HttpStatus" }
    val proxyErrors = responses.filter { it.field("id") == "123" }
    check(proxyErrors.size == 2)
    check(proxyErrors.all { it.field("code") == "502" && it.field("query") == null })
    check(proxyErrors.all { it.field("target") == "web.example:443" })
    val dnsError = responses.single { it.field("id") == "235" }
    check(dnsError.field("code") == "403" && dnsError.field("query") == "AAAA")
    val text = log.snapshot()
    check(text.contains("ERROR event=HttpStatus phase=open code=502 id=123"))
    check(text.contains("inbound=198.18.0.2:443 target=web.example:443"))
    check(text.contains("domain=lookup.example query=AAAA"))
    check(text.contains("target=[2001:db8::1]:443"))
    check(text.contains("WARNING event=EngineMessage"))
    check(
        text.contains("event=Traffic proxyAttempts=1") &&
            text.contains("httpErrors=2 affectedFlows=4")
    )
    check(text.contains("cause=Timeout"))
    check(
        listOf("DEBUG", "leak", "private.example", "Basic", "Authorization", "user:", "cookie")
            .none(text::contains)
    )
    check(
        text
            .lines()
            .filter { it.isNotBlank() }
            .all { it.split(' ')[2] in listOf("INFO", "WARNING", "ERROR") }
    )
}

/** Различить VPN и прокси, не раскрывая метки профилей в экспорте. */
private fun checkManagedEvents(log: EventJournal, engine: EngineEvents) {
    engine.observe(
        4,
        "INFO[0001] [601 0ms] outbound/http[out-sensitive]: outbound connection to api.example:443",
    )
    engine.observe(
        2,
        "ERROR[0001] [601 1ms] connection: open connection to api.example:443 using outbound/http[out-sensitive]: i/o timeout",
    )
    engine.observe(
        4,
        "INFO[0001] [602 0ms] outbound/hysteria2[out-do-not-export]: outbound packet connection to live.example:443",
    )
    engine.observe(
        2,
        "ERROR[0001] [602 2ms] connection: open packet connection to live.example:443 using outbound/hysteria2[out-do-not-export]: refused",
    )
    engine.observe(
        4,
        "INFO[0001] [603 0ms] outbound/vless[out-sensitive]: outbound connection to media.example:443",
    )
    engine.totals(115, 243)
    val managed = log.snapshot()
    check("proxyAttempts=2 directAttempts=0 vpnAttempts=2" in managed)
    check(log.entries().any { it.field("id") == "601" && it.field("route") == "proxy" })
    check(log.entries().any { it.field("id") == "602" && it.field("route") == "vpn" })
    check("sensitive" !in managed && "do-not-export" !in managed)
}

/** Проверить ограничения числа записей и размера файлов после ротации. */
private fun checkRotation(directory: File) {
    val rotating = EventJournal(File(directory, "rotation"), 512)
    repeat(340) { rotating.info("ProbeOk", "ms=$it") }
    val rotated = rotating.snapshot()
    check(rotating.entries().size == 300 && rotating.entries().first().fields == "ms=339")
    check(rotated.contains("ms=339 ") && rotated.length <= 1024)
    check(File(directory, "rotation").listFiles()!!.size == 2)
    check(!rotating.failed)
}
