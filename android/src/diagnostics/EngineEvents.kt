// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.util.LinkedHashMap

/**
 * Обработчик сообщений libbox и статистики соединений.
 *
 * @property log Журнал текущего клиента.
 */
internal class EngineEvents(private val log: EventJournal) {
    /** Шаблон управляющих кодов цвета ANSI. */
    private val colors = Regex("\\x1b\\[[0-9;]*m")

    /** Шаблон номера и возраста соединения. */
    private val prefix =
        Regex("""^(?:[A-Z]+\[\d+\] )?(?:\[(\d{1,10}) ([0-9a-z.µ]{1,20})\] )?(.*)$""")

    /** Шаблон кода ответа прокси. */
    private val status = Regex("""\bunexpected status: ([1-5]\d{2})(?: |$)""")

    /** Допустимая форма адреса и порта. */
    private val endpoint =
        Regex("""^([a-zA-Z0-9.-]{1,253}|\[[0-9a-fA-F:.]{2,45}\]):([0-9]{1,5})$""")

    /** Допустимая форма домена из DNS-запроса. */
    private val dnsName = Regex("""^([a-z0-9-]{1,63}\.)+[a-z0-9-]{1,63}$""")

    /** Контекст недавних соединений по номерам ядра. */
    private val flows =
        object : LinkedHashMap<String, NetworkFlow>(128, 0.75f, true) {
            /**
             * Ограничить число соединений в памяти.
             *
             * @param eldest Наименее востребованная запись.
             * @return Истина при превышении лимита.
             */
            override fun removeEldestEntry(eldest: MutableMap.MutableEntry<String, NetworkFlow>) =
                size > 4096
        }

    /** Число попыток подключения через прокси. */
    private var proxyAttempts = 0L

    /** Попытки через VLESS и Hysteria2 без ключей профилей. */
    private var vpnAttempts = 0L

    /** Число прямых попыток подключения. */
    private var directAttempts = 0L

    /** Число соединений с ошибками открытия. */
    private var openErrors = 0L

    /** Число соединений с ошибками передачи. */
    private var streamErrors = 0L

    /** Число соединений с тайм-аутами. */
    private var timeouts = 0L

    /** Число соединений с ошибками HTTP. */
    private var httpErrors = 0L

    /** Число соединений с предупреждениями или ошибками. */
    private var affectedFlows = 0L

    /**
     * Проверить адрес назначения.
     *
     * @param body Сообщение ядра.
     * @return Адрес с портом или null при неверном формате.
     */
    private fun destination(body: String): String? {
        val value = body.substringAfter("connection to ", "").substringBefore(' ')
        val match = endpoint.matchEntire(value) ?: return null
        if (match.groupValues[2].toInt() !in 1..65535) return null
        return value.lowercase()
    }

    /**
     * Дополнить контекст соединения.
     *
     * @param flow Сведения о соединении.
     * @param body Текст сообщения без заголовка.
     */
    private fun remember(flow: NetworkFlow, body: String) {
        if (body.startsWith("inbound/") && "connection to " in body) {
            flow.inbound = destination(body)
            flow.network = if ("packet connection" in body) "udp" else "tcp"
        }
        if (body.startsWith("dns: ")) {
            val name =
                body
                    .substringAfter("exchange failed for ", "")
                    .substringBefore(' ')
                    .trimEnd('.')
                    .lowercase()
            if (name.length <= 253 && dnsName.matches(name)) flow.domain = name
            val query = body.substringAfter(" IN ", "").substringBefore(':')
            if (query in listOf("A", "AAAA", "HTTPS", "SVCB", "PTR")) flow.query = query
        }
        if (body.startsWith("outbound/") || body.startsWith("connection: open ")) {
            if ("outbound/http[upstream]" in body || "outbound/http[out-" in body)
                flow.route = "proxy"
            else if ("outbound/vless[out-" in body || "outbound/hysteria2[out-" in body)
                flow.route = "vpn"
            else if ("[direct]" in body) flow.route = "direct"
            flow.target = destination(body) ?: flow.target
            if (
                body.startsWith("outbound/") &&
                    ("outbound connection to " in body || "outbound packet connection to " in body)
            ) {
                if (flow.route == "proxy") proxyAttempts++
                if (flow.route == "vpn") vpnAttempts++
                if (flow.route == "direct") directAttempts++
            }
        }
    }

    /**
     * Классифицировать сбой без передачи исходного текста.
     *
     * @param text Описание ошибки.
     * @param code Извлечённый код HTTP.
     * @return Код события журнала.
     */
    private fun classify(text: String, code: String?): String =
        when {
            code != null -> "HttpStatus"
            "missing fakeip" in text -> "MissingDnsMapping"
            "context canceled" in text -> "Cancelled"
            "timeout" in text || "deadline exceeded" in text || "timed out" in text -> "Timeout"
            "connection reset" in text -> "Reset"
            "broken pipe" in text -> "BrokenPipe"
            "aborted" in text -> "Aborted"
            "unreachable" in text || "no route" in text -> "Unreachable"
            "refused" in text -> "Refused"
            "x509:" in text || "certificate" in text -> "Certificate"
            "tls handshake" in text -> "TlsHandshake"
            "eof" in text || "closed by" in text || "closed network connection" in text -> "Closed"
            text.startsWith("dns:") -> "DnsFailure"
            "connection download closed:" in text || "connection upload closed:" in text -> "Closed"
            "failed" in text -> "Failed"
            else -> "EngineMessage"
        }

    /**
     * Разобрать сообщение и сохранить только значимые события.
     *
     * @param level Уровень libbox от 0 до 4, сообщения отладки игнорируются.
     * @param raw Исходная строка ядра.
     */
    @Synchronized
    fun observe(level: Int, raw: String) {
        if (level !in 0..4 || raw.isEmpty()) return
        val line = colors.replace(raw.take(4096), "").trimEnd()
        val match = prefix.matchEntire(line) ?: return
        val (id, age, body) = match.destructured
        val flow = if (id.isEmpty()) NetworkFlow() else flows.getOrPut(id) { NetworkFlow() }
        remember(flow, body)
        val rejected = body.startsWith("router: ") && "=> reject" in body
        if (level == 4 && !rejected) return

        val code = status.find(body)?.groupValues?.get(1)
        val text = body.lowercase()
        val cause =
            if (" using outbound/" in text)
                text.substringAfter(" using outbound/").substringAfter(": ")
            else text
        val event = if (rejected) "RouteRejected" else classify(cause, code)
        val phase = failurePhase(text, flow)
        val severity = severityFor(level, event, rejected)
        countFailure(flow, id, event, phase, severity, text.startsWith("connection:"), code != null)

        val fields = mutableListOf("phase=$phase")
        if (code != null) fields.add("code=$code")
        if (id.isNotEmpty()) fields.add("id=$id age=${age.replace("µ", "u")}")
        flow.domain?.let { fields.add("domain=$it") }
        flow.query?.let { fields.add("query=$it") }
        flow.network?.let { fields.add("network=$it") }
        flow.route?.let { fields.add("route=$it") }
        flow.inbound?.let { fields.add("inbound=$it") }
        flow.target?.let { fields.add("target=$it") }
        log.record(severity, event, fields.joinToString(" "))
    }

    /**
     * Определить этап сбоя по операции ядра.
     *
     * @param text Сообщение в нижнем регистре.
     * @param flow Контекст соединения.
     * @return Код этапа подключения.
     */
    private fun failurePhase(text: String, flow: NetworkFlow): String =
        when {
            text.startsWith("dns:") || flow.query != null -> "resolve"
            "open connection" in text || "open packet connection" in text -> "open"
            "download" in text -> "download"
            "upload" in text -> "upload"
            "read tcp" in text -> "read"
            "write tcp" in text -> "write"
            text.startsWith("connection:") -> "transfer"
            else -> "setup"
        }

    /**
     * Выбрать важность события.
     *
     * @param level Уровень libbox.
     * @param event Код события.
     * @param rejected Признак блокировки по правилу.
     * @return Уровень для фильтра журнала.
     */
    private fun severityFor(level: Int, event: String, rejected: Boolean): Severity =
        when {
            rejected || event == "Cancelled" -> Severity.INFO
            level == 3 || event in listOf("Reset", "Closed", "BrokenPipe", "Aborted") ->
                Severity.WARNING
            else -> Severity.ERROR
        }

    /**
     * Учесть каждую категорию сбоя один раз на соединение.
     *
     * @param flow Контекст соединения.
     * @param id Идентификатор потока.
     * @param event Причина сбоя.
     * @param phase Этап операции.
     * @param severity Уровень события.
     * @param connection Признак сообщения о соединении.
     * @param httpError Наличие кода ошибки HTTP.
     */
    private fun countFailure(
        flow: NetworkFlow,
        id: String,
        event: String,
        phase: String,
        severity: Severity,
        connection: Boolean,
        httpError: Boolean,
    ) {
        if (severity != Severity.INFO && id.isNotEmpty() && !flow.hasIssue) {
            flow.hasIssue = true
            affectedFlows++
        }
        if (phase == "open" && !flow.openError && severity != Severity.INFO) {
            flow.openError = true
            openErrors++
        } else if (
            phase != "open" && connection && !flow.streamError && severity != Severity.INFO
        ) {
            flow.streamError = true
            streamErrors++
        }
        if (event == "Timeout" && !flow.timeout) {
            flow.timeout = true
            timeouts++
        }
        if (httpError && !flow.httpError) {
            flow.httpError = true
            httpErrors++
        }
    }

    /**
     * Записать сводку с начала сеанса.
     *
     * @param up Отправлено байтов.
     * @param down Получено байтов.
     */
    @Synchronized
    fun totals(up: Long, down: Long) {
        log.info(
            "Traffic",
            "proxyAttempts=$proxyAttempts directAttempts=$directAttempts vpnAttempts=$vpnAttempts " +
                "openErrors=$openErrors streamErrors=$streamErrors timeouts=$timeouts httpErrors=$httpErrors " +
                "affectedFlows=$affectedFlows upBytes=$up downBytes=$down",
        )
    }
}
