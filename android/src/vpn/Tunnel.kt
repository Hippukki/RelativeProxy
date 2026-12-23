package app.relativeproxy

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.net.Network
import android.net.VpnService
import android.os.ParcelFileDescriptor
import android.service.quicksettings.TileService
import io.nekohasekai.libbox.*
import java.net.InetAddress
import java.net.InetSocketAddress
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit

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

        fun toggle(context: Context) {
            val intent = Intent(context, Tunnel::class.java)
            if (state.running) context.startService(intent.setAction(STOP))
            else context.startForegroundService(intent)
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

    private fun publish(status: Status) {
        if (closing && status.running) return
        state = status
        if (status.running)
            getSystemService(NotificationManager::class.java).notify(7, notification(status.title))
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
        var failureMessage = "Проверьте сохранённый профиль."
        try {
            val data = Vault.load(this)
            val profile = requireNotNull(data.activeProfile)
            require(prepare(this) == null)
            failureMessage = "Не удалось определить адрес сервера. Проверьте сеть и имя прокси."
            val ip =
                InetAddress.getAllByName(profile.host).filter(::legalIp).minByOrNull {
                    it.address.size
                } ?: error("DNS")
            target = InetSocketAddress(ip, profile.port)
            failureMessage = "Не удалось запустить сетевой модуль."
            initializeEngine()
            if (closing) return
            val configuration = config(profile, ip, data.effectiveRules)
            Libbox.checkConfig(configuration)
            val handler = Platform(this)
            platform = handler
            val box = Libbox.newCommandServer(handler, handler)
            server = box
            failureMessage =
                "Не удалось открыть VPN. Проверьте разрешение и другие VPN на устройстве."
            box.start()
            box.startOrReloadService(configuration, OverrideOptions())
            check(java.io.File(filesDir, "configuration.json").isDirectory)
            check(tunnel != null)
            if (closing) return
            startTrafficMeter()
            publish(Status(true, "Проверка выхода…"))
            schedule(1)
        } catch (e: Exception) {
            finishVpn(failureMessage)
        } catch (e: LinkageError) {
            finishVpn("Сетевой модуль несовместим с этим устройством.")
        }
    }

    private fun initializeEngine() {
        if (initialized) return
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

    private fun startTrafficMeter() {
        runCatching {
            val trafficMeter = Meter()
            val client =
                Libbox.newCommandClient(
                    trafficMeter,
                    CommandClientOptions().apply {
                        addCommand(Libbox.CommandStatus)
                        statusInterval = 1_000_000_000L
                    },
                )
            stats = client
            client.connect()
            meter = trafficMeter
        }
    }

    internal fun openInterface(): Int {
        check(!closing && prepare(this) == null)
        val builder =
            Builder()
                .setSession("Relative Proxy")
                .setMtu(Tun.MTU)
                .addAddress(Tun.IPV4, Tun.IPV4_PREFIX)
                .addAddress(Tun.IPV6, Tun.IPV6_PREFIX)
                .addDnsServer(Tun.DNS)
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

    internal fun networkChanged(network: Network?) {
        underlying = network
        serial.execute {
            if (closing || tunnel == null) return@execute
            runCatching { setUnderlyingNetworks(network?.let { arrayOf(it) }) }
            publish(Status(true, if (network == null) "Нет сети" else "Проверка выхода…"))
            schedule(2)
        }
    }

    private fun schedule(seconds: Long) {
        monitor?.cancel(false)
        if (!closing) monitor = serial.schedule({ probe() }, seconds, TimeUnit.SECONDS)
    }

    private fun probe() {
        if (closing || tunnel == null) return
        val latency = measureProxyLatency(target)
        try {
            publish(readExitStatus(latency))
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
