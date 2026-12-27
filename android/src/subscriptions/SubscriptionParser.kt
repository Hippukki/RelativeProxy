// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.net.URI
import java.net.URLDecoder
import java.nio.ByteBuffer
import java.util.Base64

/** Разбор строк подключения без выполнения полученной конфигурации поставщика. */
internal object SubscriptionParser {
    /** Предельный размер входного ответа в байтах, включая распакованное тело. */
    const val MAX_BYTES = 4 * 1024 * 1024

    /** Причина пропуска нечитабельной строки без её содержимого. */
    const val DAMAGED = "Неполная или повреждённая запись."

    /** Неподдерживаемый тип транспорта из некоторых подписок Happ. */
    const val XHTTP = "Транспорт XHTTP не поддерживается ядром 1.14.10."

    /** Проверить UTF-8 без автоматической подмены повреждённых символов. */
    fun decode(bytes: ByteArray) =
        Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes)).toString()

    /** Разобрать обычную подписку, Base64 или JSON. */
    fun parse(content: String, usage: String? = null): SubscriptionPreview {
        if (content.toByteArray().size > MAX_BYTES)
            throw DisplayIssue("Ответ поставщика слишком большой.")
        val result = SubscriptionPreview()
        var text = content.trim().removePrefix("\uFEFF").trim()
        if (text.isNotEmpty() && "://" !in text && text.none { it in "[{#" }) {
            text =
                try {
                    val encoded =
                        text.filterNot { it.isWhitespace() }.replace('-', '+').replace('_', '/')
                    decode(Base64.getDecoder().decode(encoded)).trim().removePrefix("\uFEFF").trim()
                } catch (_: Exception) {
                    throw DisplayIssue(
                        "Ответ не распознан. Попросите у поставщика обычную ссылку подписки."
                    )
                }
        }
        if (text.startsWith("{") || text.startsWith("[")) result.readJson(text)
        else
            for (raw in text.lineSequence()) {
                val line = raw.trim()
                when {
                    line.isEmpty() -> continue
                    line.startsWith("#subscription-userinfo:", true) ->
                        result.readUsage(line.substringAfter(':'))
                    line.startsWith("#") -> continue
                    line.startsWith("{") || line.startsWith("[") -> result.readJson(line)
                    else -> result.add(checked { link(line) })
                }
            }
        result.readUsage(usage)
        return result
    }

    /** Вернуть только понятную причину пропуска. */
    fun skip(reason: String = DAMAGED, damaged: Boolean = reason == DAMAGED) =
        ImportItem.create(null, null, null, null, reason, damaged)

    /** Ошибка одной записи не отменяет проверку остальных. */
    fun checked(read: () -> ImportItem): ImportItem =
        try {
            read()
        } catch (_: Exception) {
            skip()
        }

    /** Раскодировать компонент URI, сохранив буквальный плюс в пароле. */
    private fun unescape(text: String) = URLDecoder.decode(text.replace("+", "%2B"), "UTF-8")

    /** Прочитать URI без обращения к сети. */
    fun link(line: String): ImportItem {
        if (line.length > 16384 || line.any(Char::isISOControl)) return skip()
        val uri = URI(line.substringBefore('#'))
        val scheme = uri.scheme?.lowercase() ?: return skip()
        if (scheme !in setOf("vless", "hysteria2", "hy2"))
            return skip("Протокол этой записи не поддерживается.")
        val auth = unescape(uri.rawUserInfo ?: return skip())
        if (auth.isEmpty() || uri.path.orEmpty().trim('/').isNotEmpty()) return skip()
        val fields = mutableMapOf<String, String>()
        for (part in uri.rawQuery.orEmpty().split('&').filter { it.isNotEmpty() }) {
            if (part.indexOf('=') <= 0) return skip()
            val key = unescape(part.substringBefore('=')).lowercase()
            require(fields.put(key, unescape(part.substringAfter('='))) == null)
        }
        return spec(
            scheme,
            unescape(line.substringAfter('#', "")),
            fields["country"],
            null,
            uri.host ?: return skip(),
            if (uri.port < 0) 443 else uri.port,
            auth,
            fields,
        )
    }

    /** Применить одинаковую проверку подмножества параметров для JSON и URI. */
    fun spec(
        scheme: String,
        name: String?,
        country: String?,
        external: String?,
        host: String,
        port: Int,
        auth: String,
        fields: Map<String, String?>,
    ): ImportItem {
        /** Найти параметр транспорта независимо от регистра исходного ключа. */
        fun get(key: String) = fields[key.lowercase()]
        /** Отличить заданный непустой параметр от отсутствующего. */
        fun present(key: String) = !get(key).isNullOrEmpty()
        /** Определить включённый флаг небезопасного режима. */
        fun unsafe(key: String) = present(key) && get(key) != "0" && !get(key).equals("false", true)
        val type = (get("type") ?: "tcp").lowercase().let { if (it == "raw") "tcp" else it }
        if (type == "xhttp" || type == "splithttp")
            return ImportItem.create(name, country, null, null, XHTTP)
        if (
            unsafe("insecure") ||
                unsafe("allowInsecure") ||
                present("pinSHA256") ||
                present("peerCert") ||
                present("ech")
        )
            return skip("Запись требует неподдерживаемых параметров проверки TLS.")
        val sni = get("sni")?.takeUnless { it.isBlank() }?.let(::server)
        val spec =
            when (scheme) {
                "hysteria2",
                "hy2" -> {
                    if (present("obfs") && get("obfs") != "salamander")
                        return skip("Этот тип обфускации Hysteria2 не поддерживается.")
                    if (present("obfs") != present("obfs-password")) return skip()
                    if (present("mport") || present("ports") || present("hopInterval"))
                        return skip("Для Hysteria2 требуется один фиксированный порт.")
                    ServerSpec(
                        "hysteria2",
                        server(host),
                        port,
                        auth,
                        sni = sni,
                        obfsPassword = get("obfs-password"),
                    )
                }
                "vless" -> {
                    if (type == "grpc" && get("mode") == "multi")
                        return ImportItem.create(
                            name,
                            country,
                            null,
                            null,
                            "Режим gRPC multi не поддерживается. Нужен режим gun.",
                        )
                    if (
                        type !in setOf("tcp", "grpc") ||
                            get("security") != "reality" ||
                            present("encryption") && get("encryption") != "none" ||
                            present("headerType") && get("headerType") != "none" ||
                            present("mode") && get("mode") != "gun"
                    )
                        return skip(
                            "Поддерживаются VLESS TCP REALITY и VLESS gRPC REALITY в режиме gun."
                        )
                    ServerSpec(
                        "vless-$type",
                        server(host),
                        port,
                        auth,
                        sni = sni,
                        publicKey = get("pbk"),
                        shortId = get("sid"),
                        fingerprint = get("fp") ?: "chrome",
                        flow = get("flow"),
                        serviceName = get("serviceName"),
                    )
                }
                else -> return skip("Протокол этой записи не поддерживается.")
            }
        return ImportItem.create(name, country, external, spec)
    }
}
