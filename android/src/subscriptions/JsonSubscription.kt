// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray
import org.json.JSONObject
import org.json.JSONTokener

/** Ограничить глубину ещё до рекурсивного разбора системным JSONTokener. */
internal fun checkJsonDepth(text: String) {
    var depth = 0
    var quote: Char? = null
    var escaped = false
    for (character in text) {
        if (quote != null) {
            if (escaped) escaped = false
            else if (character == '\\') escaped = true else if (character == quote) quote = null
        } else
            when (character) {
                '"',
                '\'' -> quote = character
                '[',
                '{' -> require(++depth <= 32)
                ']',
                '}' -> require(--depth >= 0)
            }
    }
    require(depth == 0 && quote == null)
}

/** Выбрать только записи серверов из массива или набора выходов Xray. */
internal fun SubscriptionPreview.readJson(text: String) {
    try {
        checkJsonDepth(text)
        val parser = JSONTokener(text)
        val value = parser.nextValue()
        require(parser.nextClean() == '\u0000')
        val values =
            value as? JSONArray
                ?: (value as? JSONObject)?.optJSONArray("servers")
                ?: JSONArray().put(value)
        for (itemIndex in 0 until values.length()) {
            val root = values.get(itemIndex)
            when (root) {
                is String -> add(SubscriptionParser.checked { SubscriptionParser.link(root) })
                is JSONObject -> {
                    val list = root.optJSONArray("outbounds") ?: JSONArray().put(root)
                    for (entryIndex in 0 until list.length()) {
                        val entry = list.optJSONObject(entryIndex)
                        val type = entry.text("protocol") ?: entry.text("type")
                        if (type in setOf("direct", "freedom", "dns", "blackhole", "block"))
                            continue
                        add(SubscriptionParser.checked { fromJson(root, requireNotNull(entry)) })
                    }
                }
                else -> add(SubscriptionParser.skip())
            }
        }
    } catch (error: DisplayIssue) {
        throw error
    } catch (_: Exception) {
        add(SubscriptionParser.skip())
    }
}

/** Извлечь только простое значение параметра, не преобразовывая массивы и объекты в строку. */
private fun JSONObject?.text(key: String): String? =
    when (val value = this?.opt(key)) {
        is String,
        is Number,
        is Boolean -> value.toString()
        else -> null
    }

/** Преобразовать один объект Xray или sing-box в типизированное подключение. */
private fun fromJson(root: JSONObject, item: JSONObject): ImportItem {
    val scheme = item.text("protocol") ?: item.text("type")
    val name = root.text("remarks") ?: item.text("remarks") ?: item.text("name") ?: item.text("tag")
    val country = item.text("country") ?: root.text("country")
    val external = item.text("server_id") ?: root.text("server_id")
    val tls = item.optJSONObject("tls")
    val fields = transportFields(item, tls)
    if (fields["type"] in setOf("xhttp", "splithttp") || scheme == "xhttp")
        return ImportItem.create(name, country, null, null, SubscriptionParser.XHTTP)
    if (needsUnsupportedOptions(item, tls))
        return SubscriptionParser.skip(
            "Составное подключение или дополнительные параметры TLS не поддерживаются."
        )
    var host = item.text("server")
    var port = item.text("server_port") ?: item.text("port")
    var auth = item.text("password") ?: item.text("uuid")
    val nodes = item.optJSONObject("settings")?.optJSONArray("vnext")
    if (nodes != null) {
        val node = nodes.optJSONObject(0)
        val users = node?.optJSONArray("users")
        if (nodes.length() != 1 || users?.length() != 1)
            return SubscriptionParser.skip("Требуется одно подключение с одной учётной записью.")
        val user = users.getJSONObject(0)
        host = node.text("address")
        port = node.text("port")
        auth = user.text("id")
        fields["encryption"] = user.text("encryption")
        fields["flow"] = user.text("flow")
    } else fields["flow"] = item.text("flow")
    if (scheme == null || scheme !in setOf("vless", "hysteria2", "hy2"))
        return SubscriptionParser.skip("Протокол этой записи не поддерживается.")
    return SubscriptionParser.spec(
        scheme,
        name,
        country,
        external,
        requireNotNull(host),
        requireNotNull(port).toInt(),
        requireNotNull(auth),
        fields,
    )
}

/** Привести параметры Xray и sing-box к полям общего разбора ссылок. */
private fun transportFields(item: JSONObject, tls: JSONObject?): MutableMap<String, String?> {
    val stream = item.optJSONObject("streamSettings")
    val reality = stream?.optJSONObject("realitySettings") ?: tls?.optJSONObject("reality")
    val transport = item.optJSONObject("transport")
    val grpc = stream?.optJSONObject("grpcSettings")
    val obfs = item.optJSONObject("obfs")
    return mutableMapOf(
        "type" to
            (stream.text("network") ?: transport.text("type") ?: item.text("network") ?: "tcp"),
        "security" to
            (stream.text("security")
                ?: if (reality?.optBoolean("enabled") == true) "reality" else null),
        "sni" to (reality.text("serverName") ?: tls.text("server_name") ?: item.text("sni")),
        "pbk" to
            (reality.text("publicKey") ?: reality.text("password") ?: reality.text("public_key")),
        "sid" to (reality.text("shortId") ?: reality.text("short_id")),
        "fp" to (reality.text("fingerprint") ?: tls?.optJSONObject("utls").text("fingerprint")),
        "servicename" to (grpc.text("serviceName") ?: transport.text("service_name")),
        "mode" to (if (grpc?.optBoolean("multiMode") == true) "multi" else null),
        "obfs" to obfs.text("type"),
        "obfs-password" to obfs.text("password"),
        "insecure" to (tls.text("insecure") ?: item.text("insecure")),
        "allowinsecure" to reality.text("allowInsecure"),
    )
}

/** Не терять при импорте ограничения поставщика, которые ядро не сможет воспроизвести. */
private fun needsUnsupportedOptions(item: JSONObject, tls: JSONObject?) =
    item.has("detour") ||
        item.has("server_ports") ||
        item.optJSONObject("multiplex")?.optBoolean("enabled") == true ||
        tls?.has("certificate") == true ||
        tls?.has("certificate_public_key_sha256") == true ||
        tls?.optJSONObject("ech")?.optBoolean("enabled") == true
