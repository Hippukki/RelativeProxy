package app.relativeproxy

import java.net.InetAddress
import org.json.JSONArray
import org.json.JSONObject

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
            "mtu" to 1400,
            "address" to JSONArray(listOf("172.30.217.1/30", "fd8a:f279:64be::1/126")),
            "stack" to "gvisor",
            "auto_route" to true,
            "dns_mode" to "hijack",
        )

    val domains = plan.items.filter { it.kind == "domain" }.sortedByDescending(::domainDepth)
    val apps = plan.items.filter { it.kind == "android" }
    val direct = obj("type" to "direct", "tag" to "direct", "domain_resolver" to "remote")
    return obj(
            "inbounds" to JSONArray().put(inbound),
            "outbounds" to JSONArray().put(upstream).put(direct),
            "log" to obj("level" to "info", "timestamp" to false),
            "dns" to buildDns(domains, plan.defaultProxy && apps.all { it.proxy }),
            "route" to buildRoutes(plan.defaultProxy, domains, apps),
        )
        .toString()
}

private fun domainDepth(rule: Rule) = rule.name.count { it == '.' }

private fun buildDns(domains: List<Rule>, allAppsProxied: Boolean): JSONObject {
    val remote =
        obj(
            "type" to "https",
            "tag" to "remote",
            "server" to "1.1.1.1",
            "server_port" to 443,
            "path" to "/dns-query",
            "tls" to obj("enabled" to true, "server_name" to "cloudflare-dns.com"),
            "detour" to "upstream",
        )
    val servers = JSONArray().put(remote)
    val dns = obj("servers" to servers, "final" to "remote")
    val rules = JSONArray()
    val addressTypes = JSONArray(listOf("A", "AAAA"))
    if (domains.isNotEmpty()) {
        rules.rule(
            "query_type" to addressTypes,
            "domain_suffix" to JSONArray(domains.map { it.name }),
            "action" to "route",
            "server" to "listed",
            "rewrite_ttl" to 1,
        )
    }

    // Only the application opening a connection knows its package. If a package
    // can go direct, keep ordinary answers outside the user's domain rules.
    if (allAppsProxied) {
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

    if (rules.length() > 0) {
        servers.put(
            obj(
                "type" to "fakeip",
                "tag" to "listed",
                "inet4_range" to "198.18.0.0/15",
                "inet6_range" to "2001:2::/48",
            )
        )
        dns.put("rules", rules)
    }
    return dns
}

private fun buildRoutes(defaultProxy: Boolean, domains: List<Rule>, apps: List<Rule>): JSONObject {
    val routes = JSONArray()
    routes.addSystemRules()
    if (domains.isNotEmpty()) {
        // Match known names first, then retry after inspecting connections to cached IPs.
        val levels = domains.groupBy(::domainDepth).values
        routes.addDomainRules(levels)
        routes.addSniffRules()
        for (domain in domains.filter { it.proxy }) {
            routes.rule(
                "network" to "tcp",
                "port" to 443,
                "protocol" to "tls",
                "domain" to domain.name,
                "action" to "route-options",
                "override_address" to domain.name,
            )
        }
        routes.addDomainRules(levels)
    }
    routes.addRoutes("package_name", apps)

    val fallbackProxy = defaultProxy || apps.any { it.proxy }
    if (!defaultProxy && fallbackProxy) {
        // Unknown package names fall through to the proxy.
        routes.rule("package_name_regex" to ".+", "action" to "route", "outbound" to "direct")
    }
    if (fallbackProxy) routes.rule("network" to "udp", "action" to "reject", "no_drop" to true)

    return obj(
        "auto_detect_interface" to true,
        "rules" to routes,
        "final" to if (fallbackProxy) "upstream" else "direct",
    )
}

private fun JSONArray.rule(vararg fields: Pair<String, Any>) {
    put(obj(*fields))
}

private fun JSONArray.addSystemRules() {
    rule("port" to 53, "network" to JSONArray(listOf("tcp", "udp")), "action" to "hijack-dns")
    rule("network" to "icmp", "action" to "reject")
    rule(
        "network" to "tcp",
        "ip_cidr" to "1.1.1.1/32",
        "port" to 443,
        "action" to "route",
        "outbound" to "upstream",
    )
}

private fun JSONArray.addDomainRules(levels: Collection<List<Rule>>) {
    for (level in levels) addRoutes("domain_suffix", level)
}

private fun JSONArray.addRoutes(key: String, group: List<Rule>) {
    for ((proxy, list) in group.groupBy { it.proxy }.toSortedMap(reverseOrder())) {
        val names = JSONArray(list.map { it.name })
        if (proxy) rule(key to names, "network" to "udp", "action" to "reject", "no_drop" to true)
        rule(key to names, "action" to "route", "outbound" to if (proxy) "upstream" else "direct")
    }
}

private fun JSONArray.addSniffRules() {
    // A cached IP may need inspection. An answer already mapped by DNS must
    // never be replaced by a different TLS name.
    val unknown = obj("domain_regex" to ".+", "invert" to true)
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
