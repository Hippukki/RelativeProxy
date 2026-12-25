// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import com.google.zxing.BinaryBitmap
import com.google.zxing.RGBLuminanceSource
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeReader
import java.io.File
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketAddress
import java.util.Base64
import javax.imageio.ImageIO
import kotlin.concurrent.thread
import org.json.JSONObject

/** Тестовый сокет обмена с Desktop на локальном компьютере. */
internal class LocalSocket : Socket() {
    /**
     * Перенаправить тестовый адрес эмулятора на локальный порт.
     *
     * @param endpoint Адрес из приглашения.
     * @param timeout Время ожидания в миллисекундах.
     */
    override fun connect(endpoint: SocketAddress, timeout: Int) {
        require((endpoint as InetSocketAddress).address.hostAddress == "10.0.2.2")
        super.connect(InetSocketAddress("127.0.0.1", endpoint.port), timeout)
    }
}

/** Выход не должен зависнуть, когда вход присылает по байту чаще тайм-аута отдельного чтения. */
private fun checkProbeDeadline() {
    val port = ProbePort()
    ServerSocket(port.port, 1, InetAddress.getByName("127.0.0.1")).use { listener ->
        val trickle =
            thread(isDaemon = true) {
                runCatching {
                    listener.accept().use { socket ->
                        repeat(200) {
                            socket.getOutputStream().write(65)
                            Thread.sleep(25)
                        }
                    }
                }
            }
        val started = System.nanoTime()
        val reading = ExitReading.measure(port, "test", 300)
        val elapsed = (System.nanoTime() - started) / 1_000_000
        check(!reading.available && elapsed in 200..3500)
        check(reading.ip == null && reading.country == null && reading.failure != null)
        check(port.secret !in reading.toString())
        trickle.join(1000)
        check(!trickle.isAlive)
    }
}

/** Проверить флаг, доступное название и отсутствие устаревшей страны после смены выхода. */
private fun checkCountry() {
    val status = Status(true, "Подключено", "203.0.113.42", "NL")
    check(status.country == "Нидерланды" && status.countryWithFlag == "🇳🇱\u00a0Нидерланды")
    check(status.copy(countryCode = "JP").countryWithFlag == "🇯🇵\u00a0Япония")
    check(status.copy(countryCode = "XK").countryWithFlag.startsWith("🇽🇰"))
    for (code in listOf(null, "XX", "ZZ", "T1", "N", "nl")) {
        val unknown = status.copy(countryCode = code)
        check(unknown.country == null && unknown.countryWithFlag == "—" && unknown.ip == status.ip)
    }
    check(Status().countryWithFlag == "—")
    val partial =
        Status(
            running = true,
            selections =
                mapOf("video" to "a", "work" to "paid", "bank" to "direct", "default" to "direct"),
            checks = mapOf("direct" to ExitReading(23), "paid" to ExitReading()),
        )
    check(partial.confirmedExits == 1)
    check(partial.copy(checks = emptyMap()).confirmedExits == 0)
    check("включена" in partial.copy(lockdown = true).exclusionNotice())
    check("выключена" in partial.copy(lockdown = false).exclusionNotice())
    check("Если" in partial.exclusionNotice())
}

/**
 * Проверить приоритет доменов и резервное направление.
 *
 * @param profile Тестовый профиль.
 * @param plan Исходные правила.
 */
private fun checkRoutes(profile: Profile, plan: Rules) {
    val endpoint = InetAddress.getByName("192.0.2.3")

    /**
     * Собрать раздел маршрутов для сравнения.
     *
     * @param rules Проверяемый план.
     * @return Раздел маршрутов ядра.
     */
    fun routeFor(rules: Rules) = JSONObject(config(profile, endpoint, rules)).getJSONObject("route")

    /**
     * Проверить отсутствие обратного сопоставления IP и получить правила DNS.
     *
     * @param test Проверяемый план.
     * @return Правила DNS в порядке применения.
     */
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
    val inactive = Rules(false, listOf(Rule("windows", "chrome.exe", true)))
    check(routeFor(inactive).getString("final") == "direct")
    val mapped = inactive.mapped(setOf("com.android.chrome"))
    check(mapped.unresolvedCount == 0 && routeFor(mapped).getString("final") == "upstream")
    check(mapped.mapped(setOf("com.android.chrome")) == mapped)
}

/**
 * Проверить изменения профилей и правил на границах лимитов.
 *
 * @param profile Тестовый профиль.
 */
private fun checkEdits(profile: Profile) {
    val original = BundleV1(listOf(profile))
    val second = profile.copy(name = "Home")
    val added = original.withProfile(-1, second)
    check(added.activeProfile == second && original.activeProfile == profile)
    check(added.nameTaken("HOME", 0) && !added.nameTaken("home", 1))
    val edited = added.withProfile(0, profile.copy(port = 8080))
    check(edited.active == 0 && edited.activeProfile?.port == 8080)
    check(edited.profiles[1] == second && added.profiles[0].port == 443)
    check(original.removeProfile(0).activeProfile == null)
    check(original.effectiveRules == Rules() && !original.json().has("rules"))
    val full = BundleV1(List(64) { profile.copy(name = "Profile $it") })
    check(runCatching { full.withProfile(-1, second) }.isFailure)
    check(full.withProfile(63, second).activeProfile == second)

    val app = Rule("android", "com.android.chrome", true)
    val site = Rule("domain", app.name, false)
    val windows = Rule("windows", "chrome.exe", false)
    val rules = Rules(false, listOf(windows, app, site))
    check(rules.mapped(setOf(app.name)) == rules && rules.unresolvedCount == 1)
    val change = rules.change(app.copy(proxy = false), previous = windows)
    check(change.changesRoute && change.rules.items == listOf(site, app.copy(proxy = false)))
    check(rules.items == listOf(windows, app, site))
    check(!rules.change(app).changesRoute)
    check(rules.change(site.copy(proxy = true)).changesRoute)
    val atLimit = Rules(items = List(128) { Rule("domain", "$it.example", true) })
    check(runCatching { atLimit.change(site) }.isFailure)
    check(atLimit.change(app, previous = atLimit.items.first()).rules.items.size == 128)
}

/**
 * Проверить конфигурацию после импорта с компьютера.
 *
 * @param profile Переданный профиль.
 * @param rules Правила после сопоставления приложений.
 */
private fun checkTransferredRoutes(profile: Profile, rules: Rules) {
    val configuration = JSONObject(config(profile, InetAddress.getByName("192.0.2.3"), rules))
    val raw = configuration.getJSONObject("route").getJSONArray("rules")
    val entries = List(raw.length()) { raw.getJSONObject(it) }
    val decisions = entries.filter { it.optString("action") == "route" }
    val domains =
        decisions
            .filter { it.has("domain_suffix") }
            .map { it.getJSONArray("domain_suffix").getString(0) to it.getString("outbound") }
    val expected =
        listOf(
            "secure.files.example.test" to "upstream",
            "files.example.test" to "direct",
            "example.test" to "upstream",
            "local.test" to "direct",
        )
    check(domains == expected + expected)
    val app = decisions.single { it.has("package_name") }
    check(app.getJSONArray("package_name").getString(0) == "com.android.chrome")
    check(app.getString("outbound") == "upstream" && "player.exe" !in configuration.toString())
}

/**
 * Разрешить в приглашении только адрес, порт и два канонических 32-байтных значения. Случайные
 * символы Base64 могут совпасть с частью логина, поэтому проверяется структура.
 */
internal fun checkInvitation(qr: String, protocol: String) {
    val fields = qr.split('|')
    check(fields.size == 5 && fields[0] == protocol && fields[1] == "10.0.2.2")
    val port = fields[2].toInt()
    check(port in 1024..65535 && port.toString() == fields[2])
    for (field in fields.drop(3)) {
        val bytes = Base64.getDecoder().decode(field)
        check(bytes.size == 32 && Base64.getEncoder().encodeToString(bytes) == field)
    }
    check(fields[3] != fields[4])
}

/**
 * Выполнить проверки модели и обмена с Desktop.
 *
 * @param args Необязательные пути к тестовой сборке и изображению QR-кода.
 */
fun main(args: Array<String>) {
    ServiceCatalog.builtIn = File("../../shared/catalog/services.json").readText()
    checkManaged()
    checkSubscriptions()
    checkGroups()
    checkTraffic()
    checkProbeDeadline()
    checkJournal()
    checkCountry()
    val profile = Profile("Офис", "https", "proxy.example", 443, "demo", "t:est@ #123")
    checkEdits(profile)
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
    checkSettings(three, args.firstOrNull())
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
    for (invalidDomain in
        listOf(
            "127.0.0.1",
            "*.localhost",
            "*.a.*.com",
            "bad .example",
            "a.example/path",
            "abc.",
        )) check(runCatching { domain(invalidDomain) }.isFailure)
    check(runCatching { BundleV1.read("""{"version":2,"profiles":[]}""") }.isFailure)
    check(
        runCatching {
                BundleV1.read(
                    """{"version":1,"profiles":[],"rules":{"defaultProxy":"1","items":[]}}"""
                )
            }
            .isFailure
    )
    for ((index, plan) in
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
        File("config$index.json")
            .writeText(config(profile, InetAddress.getByName("192.0.2.3"), plan))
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
            checkInvitation(qr, "RP1")
            check(runCatching { checkInvitation("$qr|demo", "RP1") }.isFailure)
            check(
                runCatching { checkInvitation(qr.replace("10.0.2.2", "proxy.example"), "RP1") }
                    .isFailure
            )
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
                checkTransferredRoutes(got.profiles.first(), rules)
                check(pc.readLine() == "built=1" && proc.waitFor() == 0)
            } else check(result.isFailure && pc.readLine() == "built=0" && proc.waitFor() == 1)
            check(runCatching { PairClient(LocalSocket()).use { it.receive(qr) {} } }.isFailure)
        } finally {
            proc.destroyForcibly()
        }
    }
    println("TLS, ticket, pin, version, denial, consent, single use, profiles and routing passed")
    checkExtendedTransfer(args[0])
}
