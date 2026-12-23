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
    val upstream =
        obj(
            "type" to "http",
            "tag" to "upstream",
            "server" to ip.hostAddress!!,
            "server_port" to profile.port,
            "username" to profile.username,
            "password" to profile.password,
            "connect_timeout" to "12s",
        )
    if (profile.scheme == "https")
        upstream.put("tls", obj("enabled" to true, "server_name" to profile.host))
    val inbound =
        obj(
            "type" to "tun",
            "tag" to "tun-in",
            "mtu" to Tun.MTU,
            "address" to
                JSONArray(
                    listOf("${Tun.IPV4}/${Tun.IPV4_PREFIX}", "${Tun.IPV6}/${Tun.IPV6_PREFIX}")
                ),
            "stack" to "gvisor",
            "auto_route" to true,
            "dns_mode" to "hijack",
        )

    val domainLevels =
        plan.items
            .filter { it.kind == "domain" }
            .groupBy { rule -> rule.name.count { it == '.' } }
            .toSortedMap(reverseOrder())
            .values
    val direct = obj("type" to "direct", "tag" to "direct", "domain_resolver" to "remote")
    return obj(
            "inbounds" to JSONArray().put(inbound),
            "outbounds" to JSONArray().put(upstream).put(direct),
            "log" to obj("disabled" to true),
            "dns" to buildDns(domainLevels.flatten()),
            "route" to buildRoutes(plan.defaultProxy, domainLevels, plan.applications),
        )
        .toString()
}

/**
 * Настроить удалённый DNS и виртуальные адреса доменов.
 *
 * @param domains Домены в порядке приоритета.
 * @return Раздел DNS для ядра.
 */
private fun buildDns(domains: List<Rule>): JSONObject {
    val remote =
        obj(
            "type" to "https",
            "tag" to "remote",
            "server" to RESOLVER,
            "server_port" to 443,
            "path" to "/dns-query",
            "tls" to obj("enabled" to true, "server_name" to "cloudflare-dns.com"),
            "detour" to "upstream",
        )
    val servers = JSONArray().put(remote)
    val dns = obj("servers" to servers, "final" to "remote")
    if (domains.isNotEmpty()) {
        servers.put(
            obj(
                "type" to "fakeip",
                "tag" to "listed",
                "inet4_range" to "198.18.0.0/15",
                "inet6_range" to "2001:2::/48",
            )
        )
        dns.put(
            "rules",
            JSONArray()
                .put(
                    obj(
                        "query_type" to JSONArray(listOf("A", "AAAA")),
                        "domain_suffix" to JSONArray(domains.map { it.name }),
                        "action" to "route",
                        "server" to "listed",
                        "rewrite_ttl" to 1,
                    )
                ),
        )
    }
    return dns
}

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
        routes.addAll(domainRules)
    }
    routes.addAll(routeRules("package_name", apps))

    val fallbackProxy = defaultProxy || apps.any { it.proxy }
    if (!defaultProxy && fallbackProxy) {
        // Если пакет не удалось определить, сохраняем маршрут через прокси.
        routes.rule("package_name_regex" to ".+", "action" to "route", "outbound" to "direct")
    }
    if (fallbackProxy) routes.rule("network" to "udp", "action" to "reject")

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
private fun MutableList<JSONObject>.rule(vararg fields: Pair<String, Any>) {
    add(obj(*fields))
}

/** Добавить перехват DNS и маршрут контрольного запроса. */
private fun MutableList<JSONObject>.addSystemRules() {
    rule("port" to 53, "network" to JSONArray(listOf("tcp", "udp")), "action" to "hijack-dns")
    rule("network" to "icmp", "action" to "reject")
    rule(
        "network" to "tcp",
        "ip_cidr" to "$RESOLVER/32",
        "port" to 443,
        "action" to "route",
        "outbound" to "upstream",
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
            if (proxy) rule(key to names, "network" to "udp", "action" to "reject")
            rule(
                key to names,
                "action" to "route",
                "outbound" to if (proxy) "upstream" else "direct",
            )
        }
    }

/** Добавить определение домена по протоколу для адресов из кеша. */
private fun MutableList<JSONObject>.addSniffRules() {
    rule(
        "network" to "tcp",
        "action" to "sniff",
        "sniffer" to JSONArray(listOf("tls", "http")),
        "timeout" to "600ms",
    )
    rule(
        "network" to "udp",
        "port" to 443,
        "action" to "sniff",
        "sniffer" to JSONArray(listOf("quic")),
        "timeout" to "600ms",
    )
}
