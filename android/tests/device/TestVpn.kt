// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Intent
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.VpnService
import android.os.ParcelFileDescriptor
import android.os.SystemClock
import android.util.Base64
import android.util.Log
import io.nekohasekai.libbox.Libbox
import io.nekohasekai.libbox.OverrideOptions
import io.nekohasekai.libbox.SetupOptions
import java.io.File
import java.io.IOException
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketTimeoutException
import kotlin.concurrent.thread
import org.json.JSONObject

/**
 * Проверка действительного libbox.so на эмуляторе. Только тестовый пакет проходит через этот VPN.
 */
class TestVpn : VpnService() {
    /** Дескриптор тестового VPN, закрываемый после испытаний. */
    private var descriptor: ParcelFileDescriptor? = null
    /** Локальные приёмники, принадлежащие только текущему тесту. */
    private val gateways = mutableListOf<ServerSocket>()

    /** Выполнить проверку вне главного потока и закрыть ресурсы. */
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        thread {
            try {
                checkVaultMigration(applicationContext)
                if (intent?.getBooleanExtra("probe", false) == true) checkDirectExit()
                else checkNative(intent?.getStringExtra("local"))
                Log.i("RPCheck", "PASS")
            } catch (error: Throwable) {
                Log.e("RPCheck", "FAIL", error)
            } finally {
                descriptor?.close()
                gateways.forEach { it.close() }
                stopSelf()
            }
        }
        return START_NOT_STICKY
    }

    /**
     * Проверить штатный HTTPS-выход в отдельном режиме без вывода публичного IP или диагностических
     * строк.
     */
    private fun checkDirectExit() {
        BoxEnvironment.initialize(applicationContext)
        val platform = Platform(this, ::open, {}, {})
        val server = Libbox.newCommandServer(platform, platform)
        val port = ProbePort()
        val plan = SessionPlan(ClientSettings(rest = RouteGroup.rest(false)))
        val configuration = managedConfig(plan.servers, plan.routes, port)
        try {
            server.start()
            server.startOrReloadService(configuration, OverrideOptions())
            val result = ExitReading.measure(port, ExitRoute.DIRECT)
            Log.i(
                "RPCheck",
                "Direct via libbox · " +
                    (result.failure ?: "OK") +
                    " · IP=" +
                    (result.ip != null) +
                    " · country=" +
                    (result.country != null),
            )
            check(result.available && result.ip != null)
        } finally {
            runCatching { server.closeService() }
            runCatching { server.close() }
            platform.release()
        }
    }

    /** Подготовить вход VPN с такой же адресацией, как у клиента. */
    private fun open(): Int {
        val tun =
            Builder()
                .setSession("RP test")
                .addAllowedApplication(packageName)
                .addAddress(Tun.IPV4, Tun.IPV4_PREFIX)
                .addAddress(Tun.IPV6, Tun.IPV6_PREFIX)
                .setMtu(Tun.MTU)
                .addDnsServer(Tun.DNS)
                .addRoute("0.0.0.0", 0)
                .addRoute("::", 0)
                .establish() ?: error("No TUN")
        descriptor = tun
        return tun.fd
    }

    /**
     * Подменить внешний транспорт приёмником CONNECT, который возвращает метку выбранного выхода.
     */
    private fun mock(tag: String): JSONObject {
        val listener = ServerSocket(0, 10, InetAddress.getByName("127.0.0.1"))
        gateways += listener
        thread(isDaemon = true) {
            while (!listener.isClosed) {
                val socket =
                    try {
                        listener.accept()
                    } catch (_: IOException) {
                        break
                    }
                thread(isDaemon = true) {
                    runCatching {
                        socket.use {
                            it.soTimeout = 15000
                            val input = it.getInputStream().bufferedReader()
                            val out = it.getOutputStream()
                            check(input.readLine().startsWith("CONNECT "))
                            while (!input.readLine().isNullOrEmpty()) Unit
                            out.write("HTTP/1.1 200 OK\r\n\r\n".toByteArray())
                            while (input.readLine() != null) out.write("$tag\n".toByteArray())
                        }
                    }
                }
            }
        }
        return obj(
            "type" to "http",
            "tag" to tag,
            "server" to "127.0.0.1",
            "server_port" to listener.localPort,
        )
    }

    /**
     * Дождаться назначения VPN активной сетью пакета. До этого момента тест не обращается к
     * доменам.
     */
    private fun activeVpn(): Network {
        val manager = getSystemService(ConnectivityManager::class.java)
        val deadline = SystemClock.elapsedRealtime() + 12000
        while (SystemClock.elapsedRealtime() < deadline) {
            val current = manager.activeNetwork
            if (
                current != null &&
                    manager
                        .getNetworkCapabilities(current)
                        ?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true
            )
                return current
            Thread.sleep(100)
        }
        error("VPN was not activated for the test package")
    }

    /** Получить виртуальный IP для домена через VPN и открыть соединение в сети VPN. */
    private fun flow(domain: String): Socket {
        val network = activeVpn()
        val ip = network.getAllByName(domain).first { it.address.size == 4 }
        val bytes = ip.address
        check((bytes[0].toInt() and 255) == 198 && (bytes[1].toInt() and 255) in 18..19) {
            "Expected an IPv4 FakeIP"
        }
        return network.socketFactory.createSocket().apply {
            soTimeout = 4000
            connect(InetSocketAddress(ip, 443), 4000)
        }
    }

    /**
     * Проверить уже открытое соединение или его закрытие. Тайм-аут не является подтверждением
     * блокировки.
     */
    private fun Socket.expect(expected: String?) {
        val actual =
            try {
                getOutputStream().write("test\n".toByteArray())
                getInputStream().bufferedReader().readLine()
            } catch (error: SocketTimeoutException) {
                throw error
            } catch (_: IOException) {
                null
            }
        check(actual == expected) { "Expected $expected, got $actual" }
    }

    /** Сверить разбор протоколов, реальные команды селекторов и итоговый счётчик. */
    private fun checkNative(local: String?) {
        val config = checkedConfig()
        if (!local.isNullOrEmpty()) {
            runTransports(
                config,
                JSONObject(String(Base64.decode(local, Base64.URL_SAFE), Charsets.UTF_8)),
            )
            return
        }
        val out = config.getJSONArray("outbounds")
        for (index in 0 until out.length()) {
            val tag = out.getJSONObject(index).getString("tag")
            if (tag.startsWith("out-") || tag == "direct") out.put(index, mock(tag))
        }
        val platform = Platform(this, ::open, {}, {})
        val server = Libbox.newCommandServer(platform, platform)
        val quota = TestQuota()
        try {
            server.start()
            server.startOrReloadService(config.toString(), OverrideOptions())
            quota.connect()
            checkIsolation(quota)
        } finally {
            quota.close()
            runCatching { server.closeService() }
            server.close()
            platform.release()
        }
    }

    /** До запуска TUN проверить совместимость транспортов и отклонение XHTTP. */
    private fun checkedConfig(): JSONObject {
        check(File(filesDir, "configuration.json").run { isDirectory || mkdir() })
        go.Seq.setContext(applicationContext)
        Libbox.setup(
            SetupOptions().apply {
                basePath = filesDir.absolutePath
                workingPath = cacheDir.absolutePath
                tempPath = cacheDir.absolutePath
                fixAndroidStack = true
                logMaxLines = 64
                crashReportSource = "test"
            }
        )
        val config = JSONObject(testConfig(withBackup = true))
        Libbox.checkConfig(config.toString())
        Libbox.checkConfig(testConfig(true))
        val xhttp = JSONObject(config.toString())
        xhttp.getJSONArray("outbounds").getJSONObject(2).put("transport", obj("type" to "xhttp"))
        check(runCatching { Libbox.checkConfig(xhttp.toString()) }.isFailure)
        Log.i(
            "RPCheck",
            "libbox " + Libbox.version() + " TCP/gRPC REALITY + Hysteria2 config, XHTTP rejected",
        )
        return config
    }

    /** Отказ и восстановление платного сервера и смена VPN при работающем прямом соединении. */
    private fun checkIsolation(quota: TestQuota) {
        val control = quota.control
        quota.awaitPaid()
        check(runCatching { control.select("via-video", "cap-paid") }.isFailure)
        val connections = mutableListOf<Socket>()
        try {
            val work = flow("work.test").also { connections.add(it) }
            val other = flow("other.test").also { connections.add(it) }
            val video = flow("r1.googlevideo.com").also { connections.add(it) }
            val direct = flow("direct.media.test").also { connections.add(it) }
            work.expect("out-paid")
            other.expect("out-paid")
            video.expect("out-a")
            direct.expect("direct")
            flow("only.direct.media.test").use { it.expect("out-a") }
            flow("child.only.direct.media.test").use { it.expect("direct") }
            flow("fallback.test").use { it.expect("out-a") }
            quota.failPrimary()
            video.expect(null)
            val backup = flow("fallback.test").also { connections.add(it) }
            backup.expect("out-paid")
            other.expect("out-paid")
            quota.awaitWarning()
            work.expect("out-paid")
            quota.awaitLimit()
            work.expect(null)
            other.expect(null)
            backup.expect(null)
            quota.awaitClosed()
            direct.expect("direct")
            quota.recoverPrimary()
            flow("fallback.test").use { it.expect("out-a") }
            flow("r2.googlevideo.com").use { recovered ->
                recovered.expect("out-a")
                control.select("cap-b", "out-b")
                control.select("via-video", "cap-b")
                recovered.expect(null)
            }
            flow("irc-ws.chat.twitch.tv").use { it.expect("out-b") }
            control.select("via-video", "cap-a")
            quota.awaitPaid(nextMonth = true)
            flow("work.test").use { it.expect("out-paid") }
            direct.expect("direct")
            Log.i(
                "RPCheck",
                "TUN + FakeIP, strict stop, capped backup recovery, shared budget and direct isolation",
            )
        } finally {
            connections.forEach { it.close() }
        }
    }

    /** Проверить три клиентских транспорта через алиас хоста Android Emulator. */
    private fun runTransports(config: JSONObject, fixture: JSONObject) {
        val tests = mutableListOf<Int>()
        val inputs = org.json.JSONArray()
        val outgoing = org.json.JSONArray()
        val rules = org.json.JSONArray()
        val out = config.getJSONArray("outbounds")
        for (index in 0 until out.length()) {
            val server = out.getJSONObject(index)
            val tag = server.getString("tag")
            if (tag !in listOf("out-a", "out-b", "out-c")) continue
            val port = ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { it.localPort }
            tests.add(port)
            val target = fixture.getJSONObject(tag)
            server.put("server", "10.0.2.2").put("server_port", target.getInt("port"))
            server.remove("domain_resolver")
            val tls = server.getJSONObject("tls").put("server_name", "proxy.test")
            if (tag == "out-b") tls.put("certificate", fixture.getString("certificate"))
            else tls.getJSONObject("reality").put("public_key", target.getString("public"))
            inputs.put(
                obj(
                    "type" to "direct",
                    "tag" to "send-$tag",
                    "listen" to "127.0.0.1",
                    "listen_port" to port,
                    "network" to "tcp",
                    "override_address" to "127.0.0.1",
                    "override_port" to fixture.getInt("echo"),
                )
            )
            outgoing.put(server)
            rules.put(obj("inbound" to "send-$tag", "action" to "route", "outbound" to tag))
        }
        check(tests.size == 3)
        outgoing.put(obj("type" to "block", "tag" to "stop"))
        val local =
            obj(
                "inbounds" to inputs,
                "outbounds" to outgoing,
                "route" to obj("rules" to rules, "final" to "stop", "auto_detect_interface" to true),
            )
        val platform = Platform(this, { error("No TUN for transport tests") }, {}, {})
        val server = Libbox.newCommandServer(platform, platform)
        try {
            server.start()
            server.startOrReloadService(local.toString(), OverrideOptions())
            for ((index, port) in tests.withIndex()) {
                verifyEcho(port)
                Log.i(
                    "RPCheck",
                    "Protocol " + outgoing.getJSONObject(index).getString("tag") + " passed",
                )
            }
        } finally {
            runCatching { server.closeService() }
            server.close()
            platform.release()
        }
    }

    /** Убедиться, что через транспорт переданы и получены именно байты этого запроса. */
    private fun verifyEcho(port: Int) {
        Socket("127.0.0.1", port).use { socket ->
            socket.soTimeout = 15000
            val marker = ByteArray(12).also { java.security.SecureRandom().nextBytes(it) }
            socket.getOutputStream().write(marker)
            val returned = ByteArray(marker.size)
            java.io.DataInputStream(socket.getInputStream()).readFully(returned)
            check(marker.contentEquals(returned))
        }
    }
}
