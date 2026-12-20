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

internal enum class Severity {
    INFO,
    WARNING,
    ERROR,
}

internal data class LogRow(
    val utc: String,
    val level: Severity,
    val event: String,
    val fields: String,
    val session: String,
) {
    val line: String
        get() =
            "$utc $level event=$event" +
                (if (fields.isEmpty()) "" else " $fields") +
                " session=$session"
}

internal class EventJournal(
    private val directory: File,
    private val limit: Long = 4L * 1024 * 1024,
) {
    private val current = File(directory, "relative-proxy.log")
    private val previous = File(directory, "relative-proxy.previous.log")
    private val recent = ArrayDeque<LogRow>()
    private val dropped = AtomicInteger()
    private val clock =
        DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss.SSS'Z'", Locale.ROOT)
            .withZone(ZoneOffset.UTC)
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

    @Volatile
    var failed = false
        private set

    private var session = newSession()
    private val eventName = Regex("[A-Za-z][A-Za-z0-9]{0,47}")
    private val field =
        Regex(
            """(?:platform|api|version|engine|scheme|proxyIPv|port|default|domains|apps|inactive|cause|phase|type|ms|probesOk|probesFailed|next_ms|code|id|age|domain|query|network|route|inbound|target|proxyAttempts|directAttempts|openErrors|streamErrors|timeouts|httpErrors|affectedFlows|upBytes|downBytes)=[a-zA-Z0-9.\[\]:_-]{1,263}"""
        )

    private fun newSession() = UUID.randomUUID().toString().replace("-", "").take(12)

    @Synchronized
    fun startSession() {
        session = newSession()
        info("Connecting")
    }

    fun routing(protocol: String, rules: Rules, family: Int, port: Int) {
        val domains = rules.items.count { it.kind == "domain" }
        val apps = rules.items.count { it.kind == "android" }
        val inactive = rules.items.size - domains - apps
        val mode = if (rules.defaultProxy) "proxy" else "direct"
        val scheme = if (protocol == "https") "https" else "http"
        info(
            "VpnStart",
            "scheme=$scheme proxyIPv=$family port=$port default=$mode domains=$domains apps=$apps inactive=$inactive",
        )
    }

    // Only fixed event names and structured, sanitized fields enter the journal.
    // Never pass a profile, exception message, QR token or raw libbox line here.
    fun info(event: String, fields: String = "") = record(Severity.INFO, event, fields)

    fun warning(event: String, fields: String = "") = record(Severity.WARNING, event, fields)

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

    @Synchronized
    fun record(level: Severity, event: String, fields: String) {
        if (
            !eventName.matches(event) ||
                fields.length > 1200 ||
                (fields.isNotEmpty() && !fields.split(' ').all(field::matches))
        )
            return
        val row = LogRow(clock.format(Instant.now()), level, event, fields, session)
        if (recent.size == 300) recent.removeFirst()
        recent.addLast(row)
        try {
            writer.execute {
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
        } catch (_: RejectedExecutionException) {
            failed = true
            dropped.incrementAndGet()
        }
    }

    private fun append(row: LogRow) {
        if (!directory.exists()) check(directory.mkdirs())
        val bytes = (row.line + "\n").toByteArray()
        if (current.length() + bytes.size > limit && current.exists()) {
            if (previous.exists()) check(previous.delete())
            check(current.renameTo(previous))
        }
        current.appendBytes(bytes)
    }

    @Synchronized fun entries(): List<LogRow> = recent.toList().asReversed()

    // Called on a background thread. Queue a read after all pending writes, then
    // release the writer before waiting for a potentially slow document provider.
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
