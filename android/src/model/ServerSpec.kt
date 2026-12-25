// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONObject

/**
 * Параметры единственного выхода. Не содержат входов, маршрутов и настроек DNS из подписки.
 *
 * @property scheme Тип подключения с учётом транспорта VLESS.
 * @property host Адрес сервера в нормализованном виде.
 * @property port Номер порта сервера.
 * @property password Пароль прокси или Hysteria2, для VLESS — идентификатор пользователя.
 * @property username Имя пользователя HTTP-прокси.
 * @property sni Имя сервера TLS, если оно отличается от адреса подключения.
 * @property publicKey Публичный ключ сервера REALITY.
 * @property shortId Короткий идентификатор REALITY в шестнадцатеричном виде.
 * @property fingerprint Выбранный провайдером профиль ClientHello для uTLS.
 * @property flow Режим потока VLESS, например xtls-rprx-vision.
 * @property serviceName Имя службы для транспорта gRPC.
 * @property obfsPassword Пароль обфускации Salamander для Hysteria2.
 */
internal data class ServerSpec(
    val scheme: String,
    val host: String,
    val port: Int,
    val password: String,
    val username: String? = null,
    val sni: String? = null,
    val publicKey: String? = null,
    val shortId: String? = null,
    val fingerprint: String? = null,
    val flow: String? = null,
    val serviceName: String? = null,
    val obfsPassword: String? = null,
) {
    /** Перенести параметры ручного прокси предыдущей версии. */
    constructor(
        profile: Profile
    ) : this(profile.scheme, profile.host, profile.port, profile.password, profile.username)

    /** Признак профиля HTTP CONNECT. */
    val isProxy
        get() = scheme == "http" || scheme == "https"

    /** Описание протокола и транспорта без секретов. */
    val description
        get() =
            when (scheme) {
                "hysteria2" -> "Hysteria2"
                "vless-grpc" -> "VLESS · gRPC · REALITY"
                "vless-tcp" -> "VLESS · TCP · REALITY"
                else -> scheme.uppercase()
            }

    init {
        require(
            host == server(host) &&
                port in 1..65535 &&
                password.length in 1..768 &&
                password.none(Char::isISOControl)
        )
        if (sni != null) require(sni == server(sni))
        when (scheme) {
            "http",
            "https" -> profile("HTTP")
            "hysteria2" ->
                if (obfsPassword != null)
                    require(obfsPassword.length in 1..512 && obfsPassword.none(Char::isISOControl))
            "vless-tcp",
            "vless-grpc" -> {
                require(password.matches(Regex("(?i)[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}")))
                require(
                    !sni.isNullOrEmpty() && publicKey.orEmpty().matches(Regex("[A-Za-z0-9_-]{43}"))
                )
                require(shortId.orEmpty().matches(Regex("(?:[0-9a-fA-F]{2}){0,8}")))
                require(
                    fingerprint in
                        setOf(
                            "chrome",
                            "firefox",
                            "edge",
                            "safari",
                            "360",
                            "qq",
                            "ios",
                            "android",
                            "random",
                            "randomized",
                        )
                )
                require(flow.isNullOrEmpty() || scheme == "vless-tcp" && flow == "xtls-rprx-vision")
                if (scheme == "vless-grpc")
                    require(
                        serviceName != null &&
                            serviceName.length in 1..512 &&
                            serviceName.none(Char::isISOControl)
                    )
            }
            else -> throw IllegalArgumentException("Transport")
        }
    }

    /** Построить старый профиль для редактора и совместимого переноса. */
    fun profile(name: String) =
        Profile(name, scheme, host, port, requireNotNull(username), password)

    /** Собрать параметры только разрешённых протоколов по проверенным полям. */
    fun outbound(tag: String, address: String = host): JSONObject {
        val type =
            when {
                isProxy -> "http"
                scheme == "hysteria2" -> scheme
                else -> "vless"
            }
        val out =
            obj(
                "type" to type,
                "tag" to tag,
                "server" to address,
                "server_port" to port,
                "connect_timeout" to "12s",
            )
        if (':' !in address && address.any { it !in "0123456789." })
            out.put("domain_resolver", "bootstrap")
        val tls = obj("enabled" to true, "server_name" to (sni ?: host))
        if (scheme != "http") out.put("tls", tls)
        when (type) {
            "http" -> out.put("username", username).put("password", password)
            "hysteria2" -> {
                out.put("password", password)
                if (obfsPassword != null)
                    out.put("obfs", obj("type" to "salamander", "password" to obfsPassword))
            }
            else -> {
                out.put("uuid", password)
                tls.put(
                    "utls",
                    obj("enabled" to true, "fingerprint" to requireNotNull(fingerprint)),
                )
                tls.put(
                    "reality",
                    obj(
                        "enabled" to true,
                        "public_key" to requireNotNull(publicKey),
                        "short_id" to shortId.orEmpty(),
                    ),
                )
                if (!flow.isNullOrEmpty()) out.put("flow", flow)
                if (scheme == "vless-grpc")
                    out.put(
                        "transport",
                        obj("type" to "grpc", "service_name" to requireNotNull(serviceName)),
                    )
            }
        }
        return out
    }

    /** Подготовить реквизиты для шифрования в локальном хранилище. */
    fun json() =
        obj("scheme" to scheme, "host" to host, "port" to port, "password" to password)
            .put("username", username)
            .put("sni", sni)
            .put("publicKey", publicKey)
            .put("shortId", shortId)
            .put("fingerprint", fingerprint)
            .put("flow", flow)
            .put("serviceName", serviceName)
            .put("obfsPassword", obfsPassword)

    companion object {
        /** Разобрать только известные параметры одним и тем же конструктором. */
        fun read(json: JSONObject) =
            with(json) {
                ServerSpec(
                    str("scheme"),
                    server(str("host")),
                    get("port") as Int,
                    str("password"),
                    nullableText("username"),
                    nullableText("sni")?.let(::server),
                    nullableText("publicKey"),
                    nullableText("shortId"),
                    nullableText("fingerprint"),
                    nullableText("flow"),
                    nullableText("serviceName"),
                    nullableText("obfsPassword"),
                )
            }
    }

    /** Вернуть только тип подключения для безопасного отображения. */
    override fun toString() = description
}
