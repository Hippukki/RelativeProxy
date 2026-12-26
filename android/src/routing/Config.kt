// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.net.InetAddress
import org.json.JSONArray
import org.json.JSONObject

/** Общие параметры интерфейса Android и входящего адаптера sing-box. */
internal object Tun {
    /** Максимальный размер пакета в байтах. */
    const val MTU = 1400

    /** Локальный адрес IPv4. */
    const val IPV4 = "172.30.217.1"

    /** Длина префикса IPv4. */
    const val IPV4_PREFIX = 30

    /** Локальный адрес IPv6. */
    const val IPV6 = "fd8a:f279:64be::1"

    /** Длина префикса IPv6. */
    const val IPV6_PREFIX = 126

    /** Адрес виртуального DNS в туннеле. */
    const val DNS = "172.30.217.2"
}

/** Адрес удалённого DNS и проверки выхода. */
internal const val RESOLVER = "1.1.1.1"

/**
 * Сформировать конфигурацию VPN для sing-box.
 *
 * @param profile Проверенный профиль.
 * @param ip Выбранный адрес прокси.
 * @param plan Правила маршрутизации.
 * @return JSON с параметрами подключения и маршрутами.
 */
fun config(profile: Profile, ip: InetAddress, plan: Rules): String {
    require(legalIp(ip))
    val upstream = ServerSpec(profile).outbound("upstream", ip.hostAddress!!)
    val inbound = tunInbound()

    val domainLevels =
        plan.items
            .filter { it.kind == "domain" }
            .groupBy { rule -> rule.name.count { it == '.' } }
            .toSortedMap(reverseOrder())
            .values
    val apps = plan.applications
    val direct = obj("type" to "direct", "tag" to "direct", "domain_resolver" to "remote")
    return obj(
            "inbounds" to JSONArray().put(inbound),
            "outbounds" to JSONArray().put(upstream).put(direct),
            "log" to obj("level" to "info", "timestamp" to false),
            "dns" to
                buildDns(
                    domainLevels.flatten().map { it.name },
                    plan.defaultProxy && apps.all { it.proxy },
                ),
            "route" to buildRoutes(plan.defaultProxy, domainLevels, apps),
        )
        .toString()
}

/** Сформировать один вход для системного VPN. */
internal fun tunInbound() =
    obj(
        "type" to "tun",
        "tag" to "tun-in",
        "mtu" to Tun.MTU,
        "address" to
            JSONArray(listOf("${Tun.IPV4}/${Tun.IPV4_PREFIX}", "${Tun.IPV6}/${Tun.IPV6_PREFIX}")),
        "stack" to "gvisor",
        "auto_route" to true,
        "dns_mode" to "hijack",
    )

/**
 * Настроить удалённый DNS и виртуальные адреса доменов.
 *
 * @param domains Домены в порядке приоритета.
 * @param full Точные хосты без наследования поддоменами.
 * @param allAppsProxied Признак проксирования всех приложений вне доменных правил.
 * @param via Метка выхода для удалённых запросов.
 * @param deferToApp Отложить выбор выхода до определения владельца сокета.
 * @return Раздел DNS для ядра.
 */
internal fun buildDns(
    domains: List<String>,
    allAppsProxied: Boolean,
    via: String = "upstream",
    deferToApp: Boolean = false,
    full: List<String> = emptyList(),
): JSONObject {
    val remote = resolverFor("remote", via)
    val servers = JSONArray().put(remote)
    val dns = obj("servers" to servers, "final" to "remote")
    val rules = mutableListOf<JSONObject>()
    val addressTypes = JSONArray(listOf("A", "AAAA"))
    for ((field, names) in listOf("domain" to full, "domain_suffix" to domains)) {
        if (names.isEmpty()) continue
        rules.rule(
            "query_type" to addressTypes,
            field to JSONArray(names),
            "action" to "route",
            "server" to "listed",
            "rewrite_ttl" to 1,
        )
    }

    // DNS не знает приложение. Для прямого трафика сохраняем реальные адреса вне правил.
    if (deferToApp) {
        rules.rule(
            "inbound" to "tun-in",
            "query_type" to addressTypes,
            "action" to "route",
            "server" to "listed",
            "rewrite_ttl" to 1,
        )
    } else if (allAppsProxied) {
        /**
         * Добавить правило для запросов A и AAAA из туннеля.
         *
         * @param fields Условия обработки и действие.
         */
        fun addressRule(vararg fields: Pair<String, Any>) =
            rules.rule("inbound" to "tun-in", "query_type" to addressTypes, *fields)
        addressRule("action" to "evaluate", "server" to "remote")
        addressRule("match_response" to true, "ip_is_private" to true, "action" to "respond")
        addressRule(
            "match_response" to true,
            "ip_accept_any" to true,
            "action" to "route",
            "server" to "listed",
            "rewrite_ttl" to 1,
        )
        addressRule("match_response" to true, "action" to "respond")
    }

    if (rules.isNotEmpty()) {
        servers.put(
            obj(
                "type" to "fakeip",
                "tag" to "listed",
                "inet4_range" to "198.18.0.0/15",
                "inet6_range" to "2001:2::/48",
            )
        )
        dns.put("rules", JSONArray(rules))
    }
    return dns
}

/** Прикрепить DoH к выходу маршрута. Начальное разрешение серверов независимо от подписок. */
internal fun resolverFor(tag: String, via: String? = null) =
    obj(
            "type" to "https",
            "tag" to tag,
            "server" to RESOLVER,
            "server_port" to 443,
            "path" to "/dns-query",
            "tls" to obj("enabled" to true, "server_name" to "cloudflare-dns.com"),
        )
        .apply { if (via != null) put("detour", via) }

/**
 * Упорядочить системные, доменные и прикладные правила.
 *
 * @param defaultProxy Маршрут по умолчанию.
 * @param domainLevels Домены по убыванию точности.
 * @param apps Активные приложения Android.
 * @return Раздел маршрутов с резервным направлением.
 */
private fun buildRoutes(
    defaultProxy: Boolean,
    domainLevels: Collection<List<Rule>>,
    apps: List<Rule>,
): JSONObject {
    val routes = mutableListOf<JSONObject>()
    routes.addSystemRules()
    if (domainLevels.isNotEmpty()) {
        // Второй проход учитывает имена, распознанные при подключении по адресу из кеша.
        val domainRules = domainLevels.flatMap { routeRules("domain_suffix", it) }
        routes.addAll(domainRules)
        routes.addSniffRules()
        for (domain in domainLevels.asSequence().flatten().filter { it.proxy }) {
            routes.restoreName(domain.name)
        }
        routes.addAll(domainRules)
    }
    routes.addAll(routeRules("package_name", apps))

    val fallbackProxy = defaultProxy || apps.any { it.proxy }
    if (!defaultProxy && fallbackProxy) {
        // Если пакет не удалось определить, сохраняем маршрут через прокси.
        routes.rule("package_name_regex" to ".+", "action" to "route", "outbound" to "direct")
    }
    if (fallbackProxy) routes.rule("network" to "udp", "action" to "reject", "no_drop" to true)

    return obj(
        "auto_detect_interface" to true,
        "rules" to JSONArray(routes),
        "final" to if (fallbackProxy) "upstream" else "direct",
    )
}

/**
 * Добавить правило ядра.
 *
 * @param fields Поля условия и действия.
 */
internal fun MutableList<JSONObject>.rule(vararg fields: Pair<String, Any>) {
    add(obj(*fields))
}

/** Добавить перехват DNS и маршрут контрольного запроса. */
internal fun MutableList<JSONObject>.addSystemRules(pinProbe: Boolean = true) {
    rule("port" to 53, "network" to JSONArray(listOf("tcp", "udp")), "action" to "hijack-dns")
    rule("network" to "icmp", "action" to "reject")
    if (!pinProbe) return
    rule(
        "network" to "tcp",
        "ip_cidr" to "$RESOLVER/32",
        "port" to 443,
        "action" to "route",
        "outbound" to "upstream",
    )
}

/** Восстановить только точное имя из TLS для CONNECT по закешированному адресу. */
internal fun MutableList<JSONObject>.restoreName(name: String) {
    rule(
        "network" to "tcp",
        "port" to 443,
        "protocol" to "tls",
        "domain" to name,
        "action" to "route-options",
        "override_address" to name,
    )
}

/**
 * Сгруппировать назначения и запретить UDP для проксируемой группы.
 *
 * @param key Поле сопоставления ядра.
 * @param group Правила одинакового приоритета.
 * @return Последовательность действий ядра.
 */
private fun routeRules(key: String, group: List<Rule>) =
    buildList<JSONObject> {
        for ((proxy, list) in group.groupBy { it.proxy }.toSortedMap(reverseOrder())) {
            val names = JSONArray(list.map { it.name })
            if (proxy)
                rule(key to names, "network" to "udp", "action" to "reject", "no_drop" to true)
            rule(
                key to names,
                "action" to "route",
                "outbound" to if (proxy) "upstream" else "direct",
            )
        }
    }

/** Добавить определение домена по протоколу для адресов из кеша. */
internal fun MutableList<JSONObject>.addSniffRules() {
    val unknown = obj("domain_regex" to ".+", "invert" to true)

    /**
     * Включить распознавание протокола только для адресов без известного имени.
     *
     * @param transport Условие транспорта.
     * @param protocols Протоколы для распознавания.
     */
    fun sniff(transport: JSONObject, vararg protocols: String) {
        rule(
            "type" to "logical",
            "mode" to "and",
            "rules" to JSONArray(listOf(transport, unknown)),
            "action" to "sniff",
            "sniffer" to JSONArray(protocols.toList()),
            "timeout" to "600ms",
        )
    }
    sniff(obj("network" to "tcp"), "tls", "http")
    sniff(obj("network" to "udp", "port" to 443), "quic")
}
