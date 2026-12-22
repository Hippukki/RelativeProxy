package app.relativeproxy

import com.google.zxing.BinaryBitmap
import com.google.zxing.RGBLuminanceSource
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeReader
import java.io.File
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.SocketAddress
import javax.imageio.ImageIO
import org.json.JSONObject

private class LocalSocket : Socket() {
    override fun connect(endpoint: SocketAddress, timeout: Int) {
        require((endpoint as InetSocketAddress).address.hostAddress == "10.0.2.2")
        super.connect(InetSocketAddress("127.0.0.1", endpoint.port), timeout)
    }
}

private fun checkRoutes(profile: Profile, plan: Rules) {
    val endpoint = InetAddress.getByName("192.0.2.3")
    fun routeFor(rules: Rules) = JSONObject(config(profile, endpoint, rules)).getJSONObject("route")

    fun dnsRules(test: Rules): List<JSONObject> {
        val dns = JSONObject(config(profile, endpoint, test)).getJSONObject("dns")
        check(!dns.has("reverse_mapping"))
        val list = dns.optJSONArray("rules") ?: return emptyList()
        return List(list.length()) { list.getJSONObject(it) }
    }
    val managed = dnsRules(Rules())
    check(
        managed.map { it.getString("action") } == listOf("evaluate", "respond", "route", "respond")
    )
    check(
        managed.all {
            it.getString("inbound") == "tun-in" && it.getJSONArray("query_type").length() == 2
        }
    )
    check(managed[1].getBoolean("ip_is_private") && managed[2].getBoolean("ip_accept_any"))
    check(managed[2].getInt("rewrite_ttl") == 1)
    check(dnsRules(plan).size == 1)
    check(dnsRules(plan.copy(defaultProxy = true)).size == 1)
    check(dnsRules(Rules(true, listOf(Rule("android", "app.other", false)))).isEmpty())
    check(dnsRules(Rules(true, listOf(Rule("domain", "direct.test", false)))).size == 5)
    check(
        JSONObject(config(profile, endpoint, plan)).getJSONObject("log").getString("level") ==
            "info"
    )
    val route = routeFor(plan)
    val raw = route.getJSONArray("rules")
    val rules = List(raw.length()) { raw.getJSONObject(it) }
    val suffixes = rules.filter { it.has("domain_suffix") && it.has("outbound") }
    val expected = listOf("x.example.org" to "direct", "example.org" to "upstream")
    check(
        suffixes.map {
            it.getJSONArray("domain_suffix").getString(0) to it.getString("outbound")
        } == expected + expected
    )
    check(
        rules.filter { it.has("override_address") }.map { it.getString("override_address") } ==
            listOf("example.org")
    )
    check(
        rules
            .filter { it.optString("network") == "udp" && it.getString("action") == "reject" }
            .all { it.getBoolean("no_drop") }
    )
    check(
        rules
            .filter { it.getString("action") == "sniff" }
            .all {
                it.getString("mode") == "and" &&
                    it.getJSONArray("rules").getJSONObject(1).getBoolean("invert")
            }
    )
    val sniffers = rules.indices.filter { rules[it].getString("action") == "sniff" }
    check(
        rules.indexOf(suffixes[1]) < sniffers.first() &&
            sniffers.last() < rules.indexOf(suffixes[2])
    )
    check(rules.indexOf(suffixes.last()) < rules.indexOfFirst { it.has("package_name") })
    check(
        rules.any {
            it.optString("package_name_regex") == ".+" && it.optString("outbound") == "direct"
        }
    )
    check(route.getString("final") == "upstream")
    check(
        routeFor(plan.copy(items = plan.items.filter { it.kind == "domain" })).getString("final") ==
            "direct"
    )
}

fun main(args: Array<String>) {
    checkJournal()
    val profile = Profile("Офис", "https", "proxy.example", 443, "demo", "t:est@ #123")
    val data =
        BundleV1(
            listOf(profile),
            Rules(
                false,
                listOf(
                    Rule("domain", "example.org", true),
                    Rule("domain", "x.example.org", false),
                    Rule("android", "com.android.chrome", true),
                    Rule("android", "com.spotify.music", false),
                ),
            ),
        )
    checkRoutes(profile, checkNotNull(data.rules))
    check(BundleV1.read(data.json().toString()) == data)
    check(data.merge(data) == data)
    val office = profile.copy(name = "Work")
    val home = profile.copy(name = "Home")
    val three = data.copy(profiles = listOf(home, office, profile), active = 1)
    check(three.removeProfile(0) == data.copy(profiles = listOf(office, profile)))
    check(three.removeProfile(1) == data.copy(profiles = listOf(home, profile)))
    check(three.removeProfile(2) == data.copy(profiles = listOf(home, office), active = 1))
    check(data.removeProfile(0) == data.copy(profiles = emptyList()))
    check(data.merge(BundleV1(listOf(home))).rules == data.rules)
    check(data.merge(BundleV1(rules = Rules())).rules == Rules())
    check(
        data.merge(BundleV1(listOf(profile.copy(host = "x.test")))).profiles.last().name ==
            "Офис (2)"
    )
    check(domain("https://пример.рф/path") == "xn--e1afmkfd.xn--p1ai")
    for (d in
        listOf(
            "127.0.0.1",
            "*.localhost",
            "*.a.*.com",
            "bad .example",
            "a.example/path",
            "abc.",
        )) check(runCatching { domain(d) }.isFailure)
    check(runCatching { BundleV1.read("""{"version":2,"profiles":[]}""") }.isFailure)
    check(
        runCatching {
                BundleV1.read(
                    """{"version":1,"profiles":[],"rules":{"defaultProxy":"1","items":[]}}"""
                )
            }
            .isFailure
    )
    for ((i, plan) in
        listOf(
                data.rules,
                Rules(),
                Rules(false, listOf(Rule("domain", "example.test", true))),
                Rules(true, listOf(Rule("domain", "twitch.tv", false))),
                Rules(
                    true,
                    listOf(Rule("domain", "twitch.tv", false), Rule("domain", "chatgpt.com", true)),
                ),
            )
            .withIndex()) {
        File("config$i.json").writeText(config(profile, InetAddress.getByName("192.0.2.3"), plan))
    }
    if (args.isEmpty()) {
        println("Model OK")
        return
    }
    val image = ImageIO.read(File(args[1]))
    val src =
        RGBLuminanceSource(
            image.width,
            image.height,
            image.getRGB(0, 0, image.width, image.height, null, 0, image.width),
        )
    val web = QRCodeReader().decode(BinaryBitmap(HybridBinarizer(src))).text
    check(web == "RP1|192.168.1.40|54321|" + "a".repeat(44) + "|" + "b".repeat(44))
    println("Desktop QR decoded by ZXing for Java")
    for (confirm in listOf(false, true)) {
        val proc =
            ProcessBuilder("dotnet", args[0], "--pair-local")
                .redirectError(ProcessBuilder.Redirect.INHERIT)
                .start()
        try {
            val pc = proc.inputStream.bufferedReader()
            val qr = pc.readLine()
            check("demo" !in qr && "proxy.example" !in qr)
            for (bad in
                listOf(
                    qr.replace("10.0.2.2", "8.8.8.8"),
                    qr.replace("RP1", "RP2"),
                    qr.replace("10.0.2.2", "127.0.0.1"),
                    qr.replace(qr.split('|')[3], "A".repeat(43) + "="),
                    qr.replace(qr.split('|')[4], "B".repeat(43) + "="),
                )) {
                var prompted = false
                check(
                    runCatching {
                            PairClient(LocalSocket()).use { it.receive(bad) { prompted = true } }
                        }
                        .isFailure && !prompted
                )
            }
            val result = runCatching {
                PairClient(LocalSocket()).use {
                    it.receive(qr) { code ->
                        check(code == pc.readLine())
                        proc.outputStream.bufferedWriter().apply {
                            write(if (confirm) code else "deny")
                            newLine()
                            flush()
                        }
                    }
                }
            }
            if (confirm) {
                val got = result.getOrThrow()
                check(got.profiles.size == 2 && got.profiles.first().password == profile.password)
                val rules = got.rules!!.mapped(setOf("com.android.chrome"))
                check(
                    rules.items.size == 6 &&
                        Rule("android", "com.android.chrome", true) in rules.items
                )
                check(rules.items.any { it.name == "player.exe" && it.kind == "windows" })
                check(pc.readLine() == "built=1" && proc.waitFor() == 0)
            } else check(result.isFailure && pc.readLine() == "built=0" && proc.waitFor() == 1)
            check(runCatching { PairClient(LocalSocket()).use { it.receive(qr) {} } }.isFailure)
        } finally {
            proc.destroyForcibly()
        }
    }
    println("TLS, ticket, pin, version, denial, consent, single use, profiles and routing passed")
}
