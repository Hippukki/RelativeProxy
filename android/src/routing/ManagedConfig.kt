// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.net.InetAddress
import java.net.ServerSocket
import java.security.SecureRandom
import java.util.Base64
import org.json.JSONArray
import org.json.JSONObject

/** Одноразовые реквизиты локального входа для проверок. */
internal class ProbePort {
    /** Свободный порт loopback для проверок текущего сеанса. */
    val port = ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { it.localPort }
    /** Временный пароль для локальных измерений выхода. */
    val secret =
        Base64.getEncoder().encodeToString(ByteArray(32).also { SecureRandom().nextBytes(it) })
}

/** Создать селектор с закрытыми выходами до восстановления состояния лимита и проверки связи. */
private fun selector(tag: String, members: List<String>, direct: Boolean = false) =
    obj(
        "type" to "selector",
        "tag" to tag,
        "outbounds" to JSONArray(listOf(ExitRoute.BLOCK) + members),
        "default" to if (direct) ExitRoute.DIRECT else ExitRoute.BLOCK,
        "interrupt_exist_connections" to true,
    )

/** Принимать запросы измерений только для двух узлов и только с ключом текущего сеанса. */
private fun probeInput(
    port: ProbePort,
    targets: List<String>,
    rules: MutableList<JSONObject>,
): JSONObject? {
    if (targets.isEmpty()) return null
    val users =
        targets.map {
            rules.rule(
                "inbound" to "probe",
                "auth_user" to it,
                "port" to 443,
                "domain" to JSONArray(listOf("one.one.one.one", "get.geojs.io")),
                "action" to "route",
                "outbound" to it,
            )
            obj("username" to it, "password" to port.secret)
        }
    rules.rule("inbound" to "probe", "action" to "reject", "no_drop" to true)
    return obj(
        "type" to "http",
        "tag" to "probe",
        "listen" to "127.0.0.1",
        "listen_port" to port.port,
        "users" to JSONArray(users),
    )
}

/**
 * Собрать один VPN с независимыми селекторами и DNS по направлениям. Управление идёт через libbox.
 */
internal fun managedConfig(
    servers: Map<String, ServerSpec>,
    routes: List<ExitRoute>,
    probe: ProbePort,
): String {
    val rest = routes.single { it.id == ExitRoute.DEFAULT }
    require(
        routes.distinctBy { it.id }.size == routes.size &&
            routes.flatMap { it.servers }.all { it in servers }
    )
    val outbounds =
        JSONArray()
            .put(obj("type" to "block", "tag" to ExitRoute.BLOCK))
            .put(obj("type" to "direct", "tag" to "direct", "domain_resolver" to "bootstrap"))
    for ((id, spec) in servers) {
        require(ExitRoute.validTag(id))
        outbounds.put(spec.outbound("out-$id"))
        outbounds.put(selector("cap-$id", listOf("out-$id")))
    }
    for (r in routes) {
        val members = r.servers.map { "cap-$it" }.toMutableList()
        if (r.allowDirect) members.add(ExitRoute.DIRECT)
        outbounds.put(selector(r.tag, members, r.directOnly))
    }
    val rules = mutableListOf<JSONObject>()
    val targets = servers.keys.map { "cap-$it" }.toMutableList()
    if (routes.any { it.allowDirect }) targets.add(ExitRoute.DIRECT)
    val inbounds = JSONArray().put(tunInbound())
    probeInput(probe, targets, rules)?.let { inbounds.put(it) }
    rules.addSystemRules(pinProbe = false)
    fun tcpOnly(r: ExitRoute) = !r.allowDirect && r.servers.all { servers.getValue(it).isProxy }
    fun MutableList<JSONObject>.route(field: String, names: List<String>, r: ExitRoute) {
        if (names.isEmpty()) return
        if (tcpOnly(r))
            rule(
                field to JSONArray(names),
                "network" to "udp",
                "action" to "reject",
                "no_drop" to true,
            )
        rule(field to JSONArray(names), "action" to "route", "outbound" to r.tag)
    }
    routes.filter { it.alwaysDirect }.forEach { rules.route("package_name", it.applications, it) }
    val names = routes.flatMap { r -> r.domains.map { it to r } }
    val dns =
        buildDns(
            names.map { Rule("domain", it.first, false) },
            !rest.allowDirect,
            rest.tag,
            routes.any { it.applications.isNotEmpty() },
        )
    val resolvers = dns.getJSONArray("servers").put(resolverFor("bootstrap"))
    for (r in routes.filter { it.domains.isNotEmpty() }) resolvers.put(
        resolverFor("dns-${r.id}", r.tag)
    )
    if (names.isNotEmpty()) {
        val domainRules = mutableListOf<JSONObject>()
        val levels = names.groupBy { it.first.count { c -> c == '.' } }.toSortedMap(reverseOrder())
        for (level in levels.values) {
            for ((owner, group) in level.groupBy { it.second }) {
                val hosts = group.map { it.first }
                dns.getJSONArray("rules")
                    .put(
                        obj(
                            "domain_suffix" to JSONArray(hosts),
                            "action" to "route",
                            "server" to "dns-${owner.id}",
                        )
                    )
                domainRules.route("domain_suffix", hosts, owner)
            }
        }
        rules.addAll(domainRules)
        rules.addSniffRules()
        names.filter { !it.second.allowDirect }.forEach { rules.restoreName(it.first) }
        rules.addAll(domainRules)
    }
    routes
        .filterNot { it.alwaysDirect }
        .forEach { rules.route("package_name", it.applications, it) }
    val legacy = routes.singleOrNull { it.legacyFallback }
    if (legacy != null) {
        if (tcpOnly(legacy))
            rules.rule(
                "type" to "logical",
                "mode" to "and",
                "rules" to
                    JSONArray(
                        listOf(
                            obj("package_name_regex" to ".+", "invert" to true),
                            obj("network" to "udp"),
                        )
                    ),
                "action" to "reject",
                "no_drop" to true,
            )
        rules.rule(
            "package_name_regex" to ".+",
            "invert" to true,
            "action" to "route",
            "outbound" to legacy.tag,
        )
    } else if (routes.any { it.applications.isNotEmpty() && !it.directOnly })
        rules.rule(
            "package_name_regex" to ".+",
            "invert" to true,
            "action" to "reject",
            "no_drop" to true,
        )
    if (tcpOnly(rest)) rules.rule("network" to "udp", "action" to "reject", "no_drop" to true)
    return obj(
            "inbounds" to inbounds,
            "outbounds" to outbounds,
            "log" to obj("level" to "info", "timestamp" to false),
            "dns" to dns,
            "route" to
                obj(
                    "auto_detect_interface" to true,
                    "rules" to JSONArray(rules),
                    "final" to rest.tag,
                ),
        )
        .toString()
}

/** Собрать вход для проверки одного выхода без открытия VPN и без системных маршрутов. */
internal fun testServerConfig(server: ServerSpec, port: ProbePort): String {
    val rules = mutableListOf<JSONObject>()
    val input = requireNotNull(probeInput(port, listOf("test"), rules))
    return obj(
            "log" to obj("level" to "error"),
            "inbounds" to JSONArray().put(input),
            "outbounds" to
                JSONArray()
                    .put(server.outbound("test"))
                    .put(obj("type" to "block", "tag" to ExitRoute.BLOCK)),
            "dns" to
                obj("servers" to JSONArray().put(resolverFor("bootstrap")), "final" to "bootstrap"),
            "route" to obj("rules" to JSONArray(rules), "final" to ExitRoute.BLOCK),
        )
        .toString()
}
