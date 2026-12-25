// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.net.SocketTimeoutException
import java.util.Base64
import java.util.concurrent.ScheduledThreadPoolExecutor
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLHandshakeException
import javax.net.ssl.SSLSocket
import javax.net.ssl.SSLSocketFactory

/**
 * Последняя проверка одного выхода.
 *
 * @property milliseconds Время ответа HTTPS в миллисекундах или ноль при ошибке.
 * @property ip Подтверждённый адрес при наличии.
 * @property country Код страны сервиса измерения.
 * @property time Время попытки в секундах Unix.
 * @property failure Безопасное пояснение неудачной проверки без адресов и содержимого ответа.
 */
internal data class ExitReading(
    val milliseconds: Int = 0,
    val ip: String? = null,
    val country: String? = null,
    val time: Long = System.currentTimeMillis() / 1000,
    val failure: String? = null,
) {
    /** Признак успешного ответа через выбранный сервер. */
    val available
        get() = milliseconds > 0

    companion object {
        /** Разрешённый узел проверки, совпадающий с ограничением входа в конфигурации ядра. */
        private const val HOST = "one.one.one.one"

        /** Общая граница времени нужна даже при медленном поступлении отдельных байтов. */
        private val deadlines =
            ScheduledThreadPoolExecutor(1) { task ->
                    Thread(task, "exit-deadline").apply { isDaemon = true }
                }
                .apply { removeOnCancelPolicy = true }

        /**
         * Проверить выход, закрыв транспорт по общей границе времени для TCP, CONNECT, TLS и HTTP.
         */
        fun measure(port: ProbePort, tag: String, timeoutMillis: Long = 10000): ExitReading {
            val started = System.nanoTime()
            val link = Socket()
            val timer = deadlines.schedule({ link.close() }, timeoutMillis, TimeUnit.MILLISECONDS)
            var failure = "Порт проверки недоступен. Переподключите VPN."
            return try {
                link.use {
                    link.soTimeout = 8000
                    link.connect(InetSocketAddress("127.0.0.1", port.port), 3000)
                    failure = "Выход не принял запрос CONNECT. Проверьте подключение."
                    requestTunnel(link, port, tag)
                    failure = "Не удалось установить TLS с сервисом проверки."
                    val factory = SSLSocketFactory.getDefault() as SSLSocketFactory
                    (factory.createSocket(link, HOST, 443, true) as SSLSocket).use { tls ->
                        tls.soTimeout = 8000
                        tls.sslParameters =
                            tls.sslParameters.apply { endpointIdentificationAlgorithm = "HTTPS" }
                        tls.startHandshake()
                        failure = "Сервис проверки не вернул корректный ответ."
                        readTrace(tls, started)
                    }
                }
            } catch (_: SSLHandshakeException) {
                ExitReading(failure = "Не удалось подтвердить TLS. Проверьте время и сеть.")
            } catch (error: Exception) {
                val timedOut = error is SocketTimeoutException || timer.isDone
                ExitReading(failure = if (timedOut) "Выход не ответил вовремя." else failure)
            } finally {
                timer.cancel(false)
            }
        }

        /** Авторизоваться одноразовым паролем только на локальном входе. */
        private fun requestTunnel(link: Socket, port: ProbePort, tag: String) {
            val auth = Base64.getEncoder().encodeToString((tag + ":" + port.secret).toByteArray())
            val header =
                "CONNECT $HOST:443 HTTP/1.1\r\nHost: $HOST:443\r\nProxy-Authorization: Basic $auth\r\n\r\n"
            link.getOutputStream().write(header.toByteArray(Charsets.US_ASCII))
            readHeaders(link.getInputStream())
        }

        /** Разобрать ограниченный ответ HTTPS. Неизвестные адрес и страна остаются пустыми. */
        private fun readTrace(tls: SSLSocket, started: Long): ExitReading {
            val query =
                "GET /cdn-cgi/trace HTTP/1.0\r\nHost: $HOST\r\nConnection: close\r\nAccept-Encoding: identity\r\n\r\n"
            tls.getOutputStream().write(query.toByteArray(Charsets.US_ASCII))
            val input = tls.getInputStream()
            readHeaders(input)
            val elapsed = ((System.nanoTime() - started) / 1_000_000L).coerceAtLeast(1).toInt()
            val response = ByteArrayOutputStream()
            val buffer = ByteArray(1024)
            while (response.size() <= 4096) {
                val count = input.read(buffer)
                if (count < 0) break
                response.write(buffer, 0, count)
            }
            require(response.size() <= 4096)
            val fields =
                String(response.toByteArray(), Charsets.US_ASCII).lines().associate {
                    it.substringBefore('=') to it.substringAfter('=', "")
                }
            val ip =
                fields["ip"]
                    ?.takeIf { it.matches(Regex("[a-fA-F0-9:.]{1,45}")) }
                    ?.let { runCatching { server(it) }.getOrNull() }
            return ExitReading(elapsed, ip, fields["loc"]?.takeIf(::isCountry))
        }

        /** Проверить статус до чтения тела и ограничить размер заголовков. */
        private fun readHeaders(input: InputStream) {
            val bytes = ByteArrayOutputStream()
            var tail = 0
            while (bytes.size() < 16384) {
                val value = input.read()
                require(value >= 0)
                bytes.write(value)
                tail = (tail shl 8) or value
                if (tail == 0x0d0a0d0a) {
                    require(
                        bytes
                            .toString("US-ASCII")
                            .substringBefore("\r\n")
                            .matches(Regex("""HTTP/1\.[01] 200(?: .*)?"""))
                    )
                    return
                }
            }
            error("Headers")
        }
    }
}
