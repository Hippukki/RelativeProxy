package app.relativeproxy

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.VpnService
import android.os.Build
import android.os.ParcelFileDescriptor
import android.os.SystemClock
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import io.nekohasekai.libbox.*
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.Socket
import java.net.URL
import java.util.Locale
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit
import javax.net.ssl.HttpsURLConnection

data class Status(
    val running: Boolean = false,
    val title: String = "Отключено",
    val ip: String = "—",
    val country: String = "—",
    val delay: String = "—",
    val detail: String = "",
)

class Tunnel : VpnService() {
    companion object {
        const val STOP = "app.relativeproxy.STOP"
        private const val CHANNEL = "vpn"
        @Volatile
        var state = Status()
            private set

        @Volatile
        internal var meter: Meter? = null
            private set

        private val serial = Executors.newSingleThreadScheduledExecutor()
        private var initialized = false

        fun toggle(c: Context) {
            val i = Intent(c, Tunnel::class.java)
            if (state.running) c.startService(i.setAction(STOP)) else c.startForegroundService(i)
        }
    }

    private var platform: Platform? = null
    private var server: CommandServer? = null
    private var stats: CommandClient? = null
    private var tunnel: ParcelFileDescriptor? = null
    private var monitor: ScheduledFuture<*>? = null
    private var target: InetSocketAddress? = null
    @Volatile private var closing = false
    @Volatile private var underlying: Network? = null

    private fun notification(text: String): Notification {
        val content =
            PendingIntent.getActivity(
                this,
                0,
                Intent(this, Main::class.java),
                PendingIntent.FLAG_IMMUTABLE,
            )
        val stop =
            PendingIntent.getService(
                this,
                1,
                Intent(this, Tunnel::class.java).setAction(STOP),
                PendingIntent.FLAG_IMMUTABLE,
            )
        return Notification.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.mark)
            .setContentTitle("Relative Proxy")
            .setContentText(text)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setContentIntent(content)
            .setCategory(Notification.CATEGORY_SERVICE)
            .addAction(Notification.Action.Builder(null, "Отключить", stop).build())
            .build()
    }

    private fun publish(s: Status) {
        if (closing && s.running) return
        state = s
        if (s.running)
            getSystemService(NotificationManager::class.java).notify(7, notification(s.title))
        TileService.requestListeningState(this, ComponentName(this, Quick::class.java))
    }

    override fun onStartCommand(intent: Intent?, flags: Int, id: Int): Int {
        if (intent?.action == STOP) {
            disconnect()
            return START_NOT_STICKY
        }
        if (closing || state.running) return START_NOT_STICKY
        getSystemService(NotificationManager::class.java)
            .createNotificationChannel(
                NotificationChannel(CHANNEL, "Подключение", NotificationManager.IMPORTANCE_LOW)
            )
        startForeground(7, notification("Подключение…"))
        publish(Status(true, "Подключение…"))
        serial.execute { connect() }
        return START_NOT_STICKY
    }

    private fun connect() {
        var reason = "Проверьте сохранённый профиль."
        try {
            val data = Vault.load(this)
            val p = data.profiles[data.active]
            require(prepare(this) == null)
            reason = "Не удалось определить адрес сервера. Проверьте сеть и имя прокси."
            val ip =
                InetAddress.getAllByName(p.host).filter(::legalIp).minByOrNull { it.address.size }
                    ?: error("DNS")
            target = InetSocketAddress(ip, p.port)
            reason = "Не удалось запустить сетевой модуль."
            if (!initialized) {
                // libbox 1.14.10 tries to persist its full configuration for crash reports.
                // Reserve its snapshot path as a directory before any profile is handed to the
                // engine.
                val reserved = java.io.File(filesDir, "configuration.json")
                if (reserved.isFile) check(reserved.delete())
                check(reserved.isDirectory || reserved.mkdir())
                go.Seq.setContext(applicationContext)
                Libbox.setup(
                    SetupOptions().apply {
                        basePath = filesDir.absolutePath
                        workingPath = cacheDir.absolutePath
                        tempPath = cacheDir.absolutePath
                        fixAndroidStack = true
                        logMaxLines = 10
                        crashReportSource = "engine"
                    }
                )
                initialized = true
            }
            if (closing) return
            val text = config(p, ip, data.rules ?: Rules())
            Libbox.checkConfig(text)
            val handler = Platform(this)
            platform = handler
            val box = Libbox.newCommandServer(handler, handler)
            server = box
            reason = "Не удалось открыть VPN. Проверьте разрешение и другие VPN на устройстве."
            box.start()
            box.startOrReloadService(text, OverrideOptions())
            check(java.io.File(filesDir, "configuration.json").isDirectory)
            check(tunnel != null)
            if (closing) return
            runCatching {
                val m = Meter()
                stats =
                    Libbox.newCommandClient(
                        m,
                        CommandClientOptions().apply {
                            addCommand(Libbox.CommandStatus)
                            statusInterval = 1000000000L
                        },
                    )
                stats!!.connect()
                meter = m
            }
            publish(Status(true, "Проверка выхода…"))
            schedule(1)
        } catch (e: Exception) {
            finishVpn(reason)
        } catch (e: LinkageError) {
            finishVpn("Сетевой модуль несовместим с этим устройством.")
        }
    }

    internal fun openInterface(): Int {
        check(!closing && prepare(this) == null)
        val builder =
            Builder()
                .setSession("Relative Proxy")
                .setMtu(1400)
                .addAddress("172.30.217.1", 30)
                .addAddress("fd8a:f279:64be::1", 126)
                .addDnsServer("172.30.217.2")
                .addRoute("0.0.0.0", 0)
                .addRoute("::", 0)
                .setConfigureIntent(
                    PendingIntent.getActivity(
                        this,
                        0,
                        Intent(this, Main::class.java),
                        PendingIntent.FLAG_IMMUTABLE,
                    )
                )
        underlying?.let { builder.setUnderlyingNetworks(arrayOf(it)) }
        val descriptor = builder.establish() ?: error("VPN")
        tunnel?.close()
        tunnel = descriptor
        return descriptor.fd
    }

    internal fun networkChanged(n: Network?) {
        underlying = n
        serial.execute {
            if (closing || tunnel == null) return@execute
            runCatching { setUnderlyingNetworks(n?.let { arrayOf(it) }) }
            publish(Status(true, if (n == null) "Нет сети" else "Проверка выхода…"))
            schedule(2)
        }
    }

    private fun schedule(seconds: Long) {
        monitor?.cancel(false)
        if (!closing) monitor = serial.schedule({ probe() }, seconds, TimeUnit.SECONDS)
    }

    private fun probe() {
        if (closing || tunnel == null) return
        val latency =
            runCatching {
                    Socket().use { s ->
                        // Android creates a socket descriptor lazily. Bind before protect().
                        s.bind(InetSocketAddress(0))
                        check(protect(s))
                        val before = SystemClock.elapsedRealtime()
                        s.connect(target, 4000)
                        (SystemClock.elapsedRealtime() - before).coerceAtLeast(1).toString() + " мс"
                    }
                }
                .getOrDefault("—")
        try {
            val cm = getSystemService(ConnectivityManager::class.java)
            val network = cm.activeNetwork ?: error("offline")
            require(
                cm.getNetworkCapabilities(network)
                    ?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true
            )
            val c =
                network.openConnection(URL("https://1.1.1.1/cdn-cgi/trace"), Proxy.NO_PROXY)
                    as HttpsURLConnection
            val map =
                try {
                    c.connectTimeout = 6000
                    c.readTimeout = 6000
                    c.useCaches = false
                    c.instanceFollowRedirects = false
                    require(c.responseCode == 200)
                    c.inputStream.bufferedReader().use { r ->
                        r.lineSequence().take(48).associate {
                            it.substringBefore('=') to it.substringAfter('=')
                        }
                    }
                } finally {
                    c.disconnect()
                }
            val ip = map["ip"] ?: error("ip")
            require(ip.matches(Regex("[a-fA-F0-9:.]{1,45}")) && legalIp(InetAddress.getByName(ip)))
            val loc = map["loc"]?.takeIf { it.matches(Regex("[A-Z]{2}")) }.orEmpty()
            val country = Locale("", loc).getDisplayCountry(Locale("ru")).ifBlank { "—" }
            publish(Status(true, "Подключено", ip, country, latency))
            schedule(60)
        } catch (e: Exception) {
            publish(
                Status(
                    true,
                    "Выход не проверен",
                    delay = latency,
                    detail =
                        "VPN активен. Проверьте сеть и данные прокси. Повторная проверка через 15 секунд.",
                )
            )
            schedule(15)
        }
    }

    fun disconnect() {
        if (closing) return
        closing = true
        serial.execute { finishVpn("") }
    }

    private fun finishVpn(message: String) {
        closing = true
        monitor?.cancel(false)
        runCatching { stats?.disconnect() }
        runCatching { server?.closeService() }
        runCatching { server?.close() }
        runCatching { platform?.release() }
        runCatching { tunnel?.close() }
        platform = null
        server = null
        stats = null
        tunnel = null
        meter = null
        publish(Status(detail = message))
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    override fun onRevoke() {
        disconnect()
    }

    override fun onDestroy() {
        disconnect()
        super.onDestroy()
    }
}

class Quick : TileService() {
    override fun onStartListening() {
        val s = Tunnel.state
        qsTile?.apply {
            label = "Relative Proxy"
            subtitle = s.title
            state = if (s.running) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
            updateTile()
        }
    }

    override fun onClick() {
        if (isLocked) {
            unlockAndRun { tap() }
        } else tap()
    }

    private fun tap() {
        if (
            Tunnel.state.running ||
                VpnService.prepare(this) == null &&
                    runCatching { Vault.load(this).profiles.isNotEmpty() }.getOrDefault(false)
        ) {
            Tunnel.toggle(this)
        } else {
            val i = Intent(this, Main::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            if (Build.VERSION.SDK_INT >= 34)
                startActivityAndCollapse(
                    PendingIntent.getActivity(this, 0, i, PendingIntent.FLAG_IMMUTABLE)
                )
            else startActivityAndCollapse(i)
        }
    }
}
