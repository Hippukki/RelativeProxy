// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray
import org.json.JSONObject

/** Служебное имя для одной проверки страны. Не входит в селекторы групп. */
internal const val ORIGIN_PROBE = "globe-origin"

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
            if (it == ORIGIN_PROBE) {
                rules.rule(
                    "inbound" to "probe",
                    "auth_user" to it,
                    "port" to 443,
                    "domain" to "one.one.one.one",
                    "action" to "route",
                    "outbound" to ExitRoute.DIRECT,
                    "override_address" to RESOLVER,
                )
            } else rules.rule(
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
    val outbounds = managedOutbounds(servers, routes)
    val rules = mutableListOf<JSONObject>()
    val targets = servers.keys.map(ExitRoute::selectionTag).toMutableList()
    if (routes.any { it.allowDirect }) targets.add(ExitRoute.DIRECT)
    else if (servers.isNotEmpty()) targets.add(ORIGIN_PROBE)
    val inbounds = JSONArray().put(tunInbound())
    probeInput(probe, targets, rules)?.let { inbounds.put(it) }
    rules.addSystemRules(pinProbe = false)

    routes
        .filter { it.alwaysDirect }
        .forEach { rules.addRoute("package_name", it.applications, it, servers) }
    val dns = rules.addDomainRules(servers, routes, rest)
    routes
        .filterNot { it.alwaysDirect }
        .forEach { rules.addRoute("package_name", it.applications, it, servers) }
    rules.addUnknownAppRules(routes, servers)
    if (rest.tcpOnly(servers))
        rules.rule("network" to "udp", "action" to "reject", "no_drop" to true)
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

/** Связать группы с общим ограничителем каждого используемого профиля. */
private fun managedOutbounds(servers: Map<String, ServerSpec>, routes: List<ExitRoute>): JSONArray {
    val outbounds =
        JSONArray()
            .put(obj("type" to "block", "tag" to ExitRoute.BLOCK))
            .put(
                obj("type" to "direct", "tag" to ExitRoute.DIRECT, "domain_resolver" to "bootstrap")
            )
    for ((id, spec) in servers) {
        require(ExitRoute.validProfile(id))
        val outbound = ExitRoute.OUTBOUND_PREFIX + id
        outbounds.put(spec.outbound(outbound))
        outbounds.put(selector(ExitRoute.selectionTag(id), listOf(outbound)))
    }
    for (route in routes) {
        val members = route.servers.map(ExitRoute::selectionTag).toMutableList()
        if (route.allowDirect) members.add(ExitRoute.DIRECT)
        outbounds.put(selector(route.tag, members, route.directOnly))
    }
    return outbounds
}

/** Определить маршрут, где все разрешённые выходы поддерживают только TCP. */
private fun ExitRoute.tcpOnly(profiles: Map<String, ServerSpec>) =
    !allowDirect && servers.all { profiles.getValue(it).isProxy }

/** Добавить условие маршрута и при необходимости остановить UDP до перехода к общему правилу. */
private fun MutableList<JSONObject>.addRoute(
    field: String,
    names: List<String>,
    route: ExitRoute,
    servers: Map<String, ServerSpec>,
) {
    if (names.isEmpty()) return
    if (route.tcpOnly(servers))
        rule(field to JSONArray(names), "network" to "udp", "action" to "reject", "no_drop" to true)
    rule(field to JSONArray(names), "action" to "route", "outbound" to route.tag)
}

/**
 * Обработать домены от самого точного совпадения к общему и повторить правила после распознавания.
 */
private fun MutableList<JSONObject>.addDomainRules(
    servers: Map<String, ServerSpec>,
    routes: List<ExitRoute>,
    rest: ExitRoute,
): JSONObject {
    val names = routes.flatMap { route -> route.domains.map { domain -> domain to route } }
    val dns =
        buildDns(
            names.map { it.first },
            !rest.allowDirect,
            rest.tag,
            routes.any { it.applications.isNotEmpty() },
            routes.flatMap { it.full },
        )
    val resolvers = dns.getJSONArray("servers").put(resolverFor("bootstrap"))
    val owners = routes.filter { it.domains.isNotEmpty() || it.full.isNotEmpty() }
    if (owners.isEmpty()) return dns
    val domainRules = mutableListOf<JSONObject>()
    fun addHosts(owner: ExitRoute, field: String, hosts: List<String>) {
        dns.getJSONArray("rules")
            .put(obj(field to JSONArray(hosts), "action" to "route", "server" to "dns-${owner.id}"))
        domainRules.addRoute(field, hosts, owner, servers)
    }
    for (owner in owners) {
        resolvers.put(resolverFor("dns-${owner.id}", owner.tag))
        if (owner.full.isNotEmpty()) addHosts(owner, "domain", owner.full)
    }
    val levels = names.groupBy { (domain, _) -> domain.count { symbol -> symbol == '.' } }
    for (level in levels.toSortedMap(reverseOrder()).values) {
        for ((owner, group) in level.groupBy { it.second }) {
            addHosts(owner, "domain_suffix", group.map { it.first })
        }
    }
    addAll(domainRules)
    addSniffRules()
    owners
        .filterNot { it.allowDirect }
        .flatMap { it.full + it.domains }
        .distinct()
        .forEach { restoreName(it) }
    addAll(domainRules)
    return dns
}

/** Сохранить выбор прежнего режима для неизвестного приложения или исключить обход защиты. */
private fun MutableList<JSONObject>.addUnknownAppRules(
    routes: List<ExitRoute>,
    servers: Map<String, ServerSpec>,
) {
    val legacy = routes.singleOrNull { it.legacyFallback }
    if (legacy != null) {
        if (legacy.tcpOnly(servers))
            rule(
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
        rule(
            "package_name_regex" to ".+",
            "invert" to true,
            "action" to "route",
            "outbound" to legacy.tag,
        )
    } else if (routes.any { it.applications.isNotEmpty() && !it.directOnly })
        rule(
            "package_name_regex" to ".+",
            "invert" to true,
            "action" to "reject",
            "no_drop" to true,
        )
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
