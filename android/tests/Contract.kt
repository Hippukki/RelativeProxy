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

private class LocalSocket : Socket() {
    override fun connect(endpoint: SocketAddress, timeout: Int) {
        require((endpoint as InetSocketAddress).address.hostAddress == "10.0.2.2")
        super.connect(InetSocketAddress("127.0.0.1", endpoint.port), timeout)
    }
}

fun main(args: Array<String>) {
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
        listOf(data.rules!!, Rules(), Rules(false, listOf(Rule("domain", "example.test", true))))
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
