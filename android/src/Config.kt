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
    val routes = JSONArray()
    fun rule(vararg kv: Pair<String, Any>) {
        routes.put(obj(*kv))
    }
    rule("port" to 53, "network" to JSONArray(listOf("tcp", "udp")), "action" to "hijack-dns")
    rule("network" to "icmp", "action" to "reject")
    rule(
        "network" to "tcp",
        "ip_cidr" to "1.1.1.1/32",
        "port" to 443,
        "action" to "route",
        "outbound" to "upstream",
    )
    val domains =
        plan.items
            .filter { it.kind == "domain" }
            .sortedByDescending { it.name.count { c -> c == '.' } }
    val apps = plan.items.filter { it.kind == "android" }
    fun route(key: String, group: List<Rule>) {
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
        fun bySuffix() {
            domains
                .groupBy { it.name.count { c -> c == '.' } }
                .values
                .forEach { route("domain_suffix", it) }
        }
        bySuffix()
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
        bySuffix()
    }
    route("package_name", apps)
    if (!plan.defaultProxy && apps.any { it.proxy })
        rule("package_name_regex" to ".+", "action" to "route", "outbound" to "direct")
    val fallback = plan.defaultProxy || apps.any { it.proxy }
    if (fallback) rule("network" to "udp", "action" to "reject")
    val direct = obj("type" to "direct", "tag" to "direct", "domain_resolver" to "remote")
    return obj(
            "inbounds" to JSONArray().put(inbound),
            "outbounds" to JSONArray().put(upstream).put(direct),
            "log" to obj("disabled" to true),
            "dns" to dns,
            "route" to
                obj(
                    "auto_detect_interface" to true,
                    "rules" to routes,
                    "final" to if (fallback) "upstream" else "direct",
                ),
        )
        .toString()
}
