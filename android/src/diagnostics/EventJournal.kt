// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.File
import java.io.OutputStream
import java.time.Instant
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter
import java.util.ArrayDeque
import java.util.Locale
import java.util.UUID
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.RejectedExecutionException
import java.util.concurrent.ThreadPoolExecutor
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

/**
 * Журнал подключений с последовательной записью, ротацией и экспортом.
 *
 * @property directory Каталог приложения вне резервного копирования.
 * @property limit Предельный размер одной части журнала в байтах.
 */
internal class EventJournal(
    private val directory: File,
    private val limit: Long = 4L * 1024 * 1024,
) {
    /** Текущая часть журнала. */
    private val current = File(directory, "relative-proxy.log")

    /** Предыдущая часть для объединённого экспорта. */
    private val previous = File(directory, "relative-proxy.previous.log")

    /** Последние события для окна журнала. */
    private val recent = ArrayDeque<LogRow>()

    /** Количество событий, потерянных при переполнении очереди. */
    private val dropped = AtomicInteger()

    /** Формат времени UTC с миллисекундами. */
    private val clock =
        DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss.SSS'Z'", Locale.ROOT)
            .withZone(ZoneOffset.UTC)

    /** Общая очередь записи и получения снимков. */
    private val writer =
        ThreadPoolExecutor(
                1,
                1,
                15,
                TimeUnit.SECONDS,
                ArrayBlockingQueue(8192),
                { task -> Thread(task, "RelativeProxy Journal").apply { isDaemon = true } },
            )
            .apply { allowCoreThreadTimeOut(true) }

    /** Признак неполной записи событий на диск. */
    @Volatile
    var failed = false
        private set

    /** Идентификатор текущего подключения. */
    private var session = newSession()

    /** Допустимая форма кода события. */
    private val eventName = Regex("[A-Za-z][A-Za-z0-9]{0,47}")

    /** Разрешённые имена и состав значений полей журнала. */
    private val field =
        Regex(
            """(?:platform|api|version|engine|scheme|proxyIPv|port|default|domains|apps|inactive|cause|phase|type|ms|probesOk|probesFailed|next_ms|code|id|age|domain|query|network|route|inbound|target|proxyAttempts|directAttempts|vpnAttempts|openErrors|streamErrors|timeouts|httpErrors|affectedFlows|upBytes|downBytes)=[a-zA-Z0-9.\[\]:_-]{1,263}"""
        )

    /**
     * Создать идентификатор сеанса.
     *
     * @return Случайная строка из двенадцати шестнадцатеричных цифр.
     */
    private fun newSession() = UUID.randomUUID().toString().replace("-", "").take(12)

    /** Начать новый сеанс и отметить попытку подключения. */
    @Synchronized
    fun startSession() {
        session = newSession()
        info("Connecting")
    }

    /**
     * Записать параметры маршрутизации без имён сайтов и приложений.
     *
     * @param protocol Протокол подключения.
     * @param rules План маршрутов.
     * @param family Версия IP сервера.
     * @param port Номер порта прокси.
     */
    fun routing(protocol: String, rules: Rules, family: Int, port: Int) {
        val domains = rules.items.count { it.kind == "domain" }
        val apps = rules.applications.size
        val inactive = rules.unresolvedCount
        val mode = if (rules.defaultProxy) "proxy" else "direct"
        val scheme = if (protocol == "https") "https" else "http"
        info(
            "VpnStart",
            "scheme=$scheme proxyIPv=$family port=$port default=$mode domains=$domains apps=$apps inactive=$inactive",
        )
    }

    /**
     * Записать информационное событие.
     *
     * @param event Код события.
     * @param fields Проверенные параметры без секретов.
     */
    fun info(event: String, fields: String = "") = record(Severity.INFO, event, fields)

    /**
     * Записать предупреждение.
     *
     * @param event Код события.
     * @param fields Проверенные параметры без секретов.
     */
    fun warning(event: String, fields: String = "") = record(Severity.WARNING, event, fields)

    /**
     * Записать категорию ошибки без текста исключения.
     *
     * @param event Код события.
     * @param cause Причина сбоя.
     * @param fields Дополнительные параметры.
     */
    fun error(event: String, cause: Throwable, fields: String = "") {
        val category =
            when (cause) {
                is java.net.UnknownHostException -> "Dns"
                is java.net.SocketTimeoutException -> "Timeout"
                is java.net.ConnectException -> "Connect"
                is javax.net.ssl.SSLException -> "Tls"
                is java.io.IOException -> "IO"
                is SecurityException -> "Permission"
                is LinkageError -> "NativeLibrary"
                is IllegalArgumentException -> "InvalidInput"
                is IllegalStateException -> "InvalidState"
                else -> "Operation"
            }
        record(Severity.ERROR, event, "cause=$category $fields".trimEnd())
    }

    /**
     * Проверить поля и передать событие в память и очередь записи.
     *
     * @param level Важность сообщения.
     * @param event Фиксированный код события.
     * @param fields Параметры без исходного текста ядра и данных входа.
     * @param localDetail Описание переключения, видимое только на устройстве.
     */
    @Synchronized
    fun record(level: Severity, event: String, fields: String, localDetail: String? = null) {
        if (
            !eventName.matches(event) ||
                fields.length > 1200 ||
                (fields.isNotEmpty() && !fields.split(' ').all(field::matches))
        )
            return
        val row = LogRow(clock.format(Instant.now()), level, event, fields, session, localDetail)
        if (recent.size == 300) recent.removeFirst()
        recent.addLast(row)
        try {
            writer.execute { writePending(row) }
        } catch (_: RejectedExecutionException) {
            failed = true
            dropped.incrementAndGet()
        }
    }

    /**
     * Записать пропуски очереди перед очередным событием.
     *
     * @param row Подготовленная запись.
     */
    private fun writePending(row: LogRow) {
        try {
            val lost = dropped.getAndSet(0)
            if (lost > 0)
                append(
                    row.copy(
                        level = Severity.WARNING,
                        event = "LogOverflow",
                        fields = "count=$lost",
                    )
                )
            append(row)
        } catch (_: Exception) {
            failed = true
        }
    }

    /**
     * Выполнить ротацию при необходимости и сохранить событие.
     *
     * @param row Запись для файла.
     */
    private fun append(row: LogRow) {
        if (!directory.exists()) check(directory.mkdirs())
        val bytes = (row.line + "\n").toByteArray()
        if (current.length() + bytes.size > limit && current.exists()) {
            if (previous.exists()) check(previous.delete())
            check(current.renameTo(previous))
        }
        current.appendBytes(bytes)
    }

    /**
     * Получить снимок последних событий.
     *
     * @return Список от новых событий к старым.
     */
    @Synchronized fun entries(): List<LogRow> = recent.toList().asReversed()

    /**
     * Выгрузить обе части журнала после завершения ожидающих записей.
     *
     * @param stream Поток выбранного пользователем документа.
     */
    fun export(stream: OutputStream) {
        val snapshot =
            writer
                .submit<List<ByteArray>> {
                    listOf(previous, current)
                        .filter { it.isFile }
                        .map {
                            check(it.length() <= limit)
                            it.readBytes()
                        }
                }
                .get()
        check(snapshot.isNotEmpty())
        snapshot.forEach { stream.write(it) }
        stream.flush()
    }
}
