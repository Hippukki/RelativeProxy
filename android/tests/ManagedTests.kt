// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.File
import org.json.JSONObject

/** Сформировать тестовые маршруты для общего сетевого стенда с Desktop и эмулятора. */
internal fun testConfig(bankRule: Boolean = false, withBackup: Boolean = false): String {
    val servers =
        mapOf(
            "a" to
                ServerSpec(
                    "vless-tcp",
                    "192.0.2.10",
                    443,
                    "00000000-0000-4000-8000-000000000001",
                    sni = "test.example.org",
                    publicKey = "AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA",
                    shortId = "0123456789abcdef",
                    fingerprint = "chrome",
                    flow = "xtls-rprx-vision",
                ),
            "b" to ServerSpec("hysteria2", "192.0.2.11", 443, "demo", sni = "test.example.org"),
            "c" to
                ServerSpec(
                    "vless-grpc",
                    "grpc.example.org",
                    443,
                    "00000000-0000-4000-8000-000000000002",
                    sni = "test.example.org",
                    publicKey = "AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA",
                    shortId = "01",
                    fingerprint = "chrome",
                    serviceName = "demo",
                ),
            "paid" to ServerSpec("https", "proxy.example", 8443, "test", "demo"),
        )
    val catalog = testCatalog()
    val routes =
        listOf(
            ExitRoute("default", emptyList(), true),
            ExitRoute(
                "video",
                listOf("a", "b", "c"),
                domains =
                    listOf("media.test", "live.test") +
                        catalog.get("youtube").domains +
                        catalog.get("twitch").domains,
                full =
                    listOf("only.direct.media.test") +
                        catalog.get("twitch").full +
                        catalog.get("youtube").full,
            ),
            ExitRoute(
                "work",
                listOf("paid"),
                domains = listOf("work.test") + catalog.get("chatgpt").domains,
                full = catalog.get("chatgpt").full,
            ),
            ExitRoute("shared", listOf("paid"), domains = listOf("other.test")),
            ExitRoute("exception", emptyList(), true, listOf("direct.media.test")),
        )
    val port = ProbePort()
    if (withBackup) {
        val backup = ExitRoute("reserve", listOf("a", "paid"), domains = listOf("fallback.test"))
        return managedConfig(servers, routes + backup, port)
    }
    if (bankRule) {
        val bank =
            ExitRoute(
                "bank",
                emptyList(),
                true,
                applications = listOf("test.bank"),
                alwaysDirect = true,
            )
        return managedConfig(servers, routes + bank, port)
    }
    check(runCatching { managedConfig(servers - "b", routes, port) }.isFailure)
    for (reserved in listOf(ExitRoute.DIRECT, ExitRoute.BLOCK, ExitRoute.DEFAULT)) {
        val invalid = servers + (reserved to servers.getValue("paid"))
        check(runCatching { ExitRoute("video", listOf(reserved)) }.isFailure)
        check(runCatching { managedConfig(invalid, routes, port) }.isFailure)
    }
    return managedConfig(servers, routes, port)
}

/** Проверить состав конфигурации перед передачей стенду. */
internal fun checkManaged() {
    val json = testConfig()
    check(ORIGIN_PROBE !in json)
    val only = managedConfig(
        mapOf("paid" to ServerSpec("https", "proxy.example", 443, "demo", "demo")),
        listOf(ExitRoute(ExitRoute.DEFAULT, listOf("paid"))),
        ProbePort(),
    )
    val rulesOnly = JSONObject(only).getJSONObject("route").getJSONArray("rules")
    val origin = List(rulesOnly.length()) { rulesOnly.getJSONObject(it) }
        .single { it.optString("auth_user") == ORIGIN_PROBE }
    check(origin.getString("inbound") == "probe" && origin.getInt("port") == 443)
    check(origin.getString("outbound") == ExitRoute.DIRECT && origin.getString("domain") == "one.one.one.one")
    check(origin.getString("override_address") == RESOLVER)
    val raw = JSONObject(json)
    check(!raw.has("services"))
    val all = raw.getJSONArray("outbounds")
    val tags = List(all.length()) { all.getJSONObject(it) }.associateBy { it.getString("tag") }
    val members = tags.getValue("via-video").getJSONArray("outbounds")
    check(
        List(members.length()) { members.getString(it) } ==
            listOf("stopped", "cap-a", "cap-b", "cap-c")
    )
    check(tags.getValue("cap-paid").getString("default") == "stopped")
    check(tags.getValue("out-c").getJSONObject("transport").getString("type") == "grpc")
    check(runCatching { ServerSpec("xhttp", "test.example", 443, "demo") }.isFailure)
    val rules = JSONObject(testConfig(true)).getJSONObject("route").getJSONArray("rules")
    val entries = List(rules.length()) { rules.getJSONObject(it) }
    check(
        entries.indexOfFirst { it.has("package_name") } in
            0 until entries.indexOfFirst { it.has("domain_suffix") }
    )
    File("config-managed.json").writeText(json)
}
