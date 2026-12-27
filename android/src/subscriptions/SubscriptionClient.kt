// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.net.Proxy
import java.net.URI
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec
import javax.net.ssl.HttpsURLConnection

/** Проверка списка по HTTPS без перенаправления личной ссылки на другой адрес. */
internal object SubscriptionClient {
    /** Проверить схему и удалить фрагмент, который не отправляется поставщику. */
    fun address(value: String): URI {
        try {
            val uri = URI(value.trim().substringBefore('#'))
            require(
                value.length <= 8192 &&
                    value.none(Char::isISOControl) &&
                    uri.scheme.equals("https", true) &&
                    uri.userInfo == null &&
                    uri.port != 0 &&
                    uri.port <= 65535 &&
                    !uri.host.isNullOrEmpty()
            )
            server(uri.host)
            return uri
        } catch (_: Exception) {
            throw DisplayIssue("Вставьте выданную провайдером ссылку HTTPS без логина в адресе.")
        }
    }

    /** Проверить, пора ли обновить подписку, с увеличенным интервалом после успеха. */
    fun due(source: SubscriptionRecord, now: Long) =
        source.auto &&
            source.url != null &&
            now - source.lastAttempt >=
                if (source.lastAttempt > source.lastSuccess) 3600L else 86400L

    /** Получить отдельный HWID для каждого поставщика без аппаратных данных и адреса подписки. */
    private fun deviceId(uri: URI, readKey: () -> ByteArray): String {
        try {
            val key = readKey()
            try {
                require(key.size == 32)
                val port = if (uri.port == -1 || uri.port == 443) "" else ":${uri.port}"
                val origin = "https://${uri.host.lowercase()}$port"
                val mac = Mac.getInstance("HmacSHA256")
                mac.init(SecretKeySpec(key, "HmacSHA256"))
                return mac.doFinal(origin.toByteArray()).take(16).joinToString("") {
                    "%02X".format(it)
                }
            } finally {
                key.fill(0)
            }
        } catch (_: Exception) {
            throw DisplayIssue(
                "Не удалось получить идентификатор устройства. Проверьте локальное хранилище."
            )
        }
    }

    /** Передавать ID и название ОС только после согласия для этой ссылки. */
    fun requestHeaders(uri: URI, sendDeviceId: Boolean, readKey: () -> ByteArray) = buildMap {
        put("User-Agent", "RelativeProxy/1")
        if (sendDeviceId) {
            put("X-HWID", deviceId(uri, readKey))
            put("X-Device-OS", "Android")
        }
    }

    /** Отличить отказ провайдера от списка серверов даже при HTTP 200 и корректных ссылках. */
    fun readResponse(
        code: Int,
        sentDeviceId: Boolean,
        header: (String) -> String?,
        body: () -> String,
    ): SubscriptionPreview {
        if (code !in 200..299 && code != 403 && code != 404) throw DisplayIssue(explain(code))
        fun flag(name: String) = header(name)?.trim().equals("true", ignoreCase = true)
        val full = flag("x-hwid-max-devices-reached")
        // Старый флаг limit приходит и при отсутствии HWID. Сначала проверяем точную причину.
        if (!full && flag("x-hwid-not-supported")) {
            if (sentDeviceId)
                throw DisplayIssue(
                    "Провайдер не принял идентификатор устройства. Обратитесь в поддержку подписки."
                )
            return SubscriptionPreview(requiresDeviceId = true)
        }
        if (full || flag("x-hwid-limit"))
            throw DisplayIssue(
                "Достигнут лимит устройств. Удалите старое устройство у провайдера и повторите проверку."
            )
        if (code !in 200..299) throw DisplayIssue(explain(code))
        val usage = header("subscription-userinfo")
        return SubscriptionParser.parse(body(), usage)
    }

    /** Получить и разобрать ответ в фоновом потоке. */
    fun check(source: SubscriptionRecord, readKey: () -> ByteArray): SubscriptionPreview {
        val uri = address(requireNotNull(source.url))
        try {
            val req = uri.toURL().openConnection(Proxy.NO_PROXY) as HttpsURLConnection
            try {
                req.connectTimeout = 10000
                req.readTimeout = 12000
                req.instanceFollowRedirects = false
                req.useCaches = false
                requestHeaders(uri, source.sendDeviceId, readKey).forEach { (name, value) ->
                    req.setRequestProperty(name, value)
                }
                val deadline = System.nanoTime() + 25_000_000_000L
                return readResponse(req.responseCode, source.sendDeviceId, req::getHeaderField) {
                    if (req.contentLengthLong > SubscriptionParser.MAX_BYTES)
                        throw DisplayIssue("Ответ поставщика слишком большой.")
                    req.inputStream.use { read(it, deadline) }
                }
            } finally {
                req.disconnect()
            }
        } catch (error: DisplayIssue) {
            throw error
        } catch (_: java.net.SocketTimeoutException) {
            throw DisplayIssue("Поставщик не ответил вовремя. Повторите проверку позже.")
        } catch (_: Exception) {
            throw DisplayIssue(
                "Не удалось получить список. Проверьте ссылку и подключение к интернету."
            )
        }
    }

    /** Ограничить размер и продолжительность загрузки в том числе для сжатых ответов. */
    fun read(input: InputStream, deadline: Long): String {
        val out = ByteArrayOutputStream()
        val buffer = ByteArray(16384)
        try {
            while (true) {
                if (Thread.currentThread().isInterrupted || System.nanoTime() >= deadline)
                    throw java.net.SocketTimeoutException()
                val count = input.read(buffer)
                if (count < 0) break
                if (out.size() + count > SubscriptionParser.MAX_BYTES)
                    throw DisplayIssue("Ответ поставщика слишком большой.")
                out.write(buffer, 0, count)
            }
            return SubscriptionParser.decode(out.toByteArray())
        } finally {
            buffer.fill(0)
        }
    }

    /** Объяснить код отказа без текста ответа и полных адресов. */
    fun explain(code: Int) =
        when (code) {
            in 300..399 -> "Провайдер перенаправляет запрос. Запросите у него прямую ссылку HTTPS."
            401,
            403 ->
                "Провайдер отказал в доступе. Проверьте срок действия и ограничения на устройства."
            404,
            410 -> "Провайдер не нашёл эту подписку. Уточните ссылку и срок действия."
            429 -> "Слишком много запросов. Повторите проверку позже."
            else -> "Поставщик недоступен (HTTP $code). Повторите попытку."
        }
}
