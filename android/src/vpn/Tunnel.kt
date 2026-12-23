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

/** Служба управления VPN и сетевым ядром Android. */
class Tunnel : VpnService() {
    companion object {
        /** Действие остановки VPN. */
        const val STOP = "app.relativeproxy.STOP"

        /** Идентификатор канала уведомлений. */
        private const val CHANNEL = "vpn"

        /** Последнее опубликованное состояние VPN. */
        @Volatile
        var state = Status()
            private set

        /** Источник показателей трафика текущего подключения. */
        @Volatile
        internal var meter: Meter? = null
            private set

        /** Последовательный исполнитель операций VPN. */
        private val serial = Executors.newSingleThreadScheduledExecutor()

        /** Признак завершённой настройки libbox. */
        private var initialized = false

        /**
         * Запустить службу или отправить ей команду остановки.
         *
         * @param context Контекст вызывающего компонента.
         */
        fun toggle(context: Context) {
            val intent = Intent(context, Tunnel::class.java)
            if (state.running) context.startService(intent.setAction(STOP))
            else context.startForegroundService(intent)
        }
    }

    /** Адаптер сетевых функций Android. */
    private var platform: Platform? = null

    /** Сервер управления ядром. */
    private var server: CommandServer? = null

    /** Клиент подписки на статистику. */
    private var stats: CommandClient? = null

    /** Дескриптор открытого VPN-интерфейса. */
    private var tunnel: ParcelFileDescriptor? = null

    /** Запланированная проверка выхода. */
    private var monitor: ScheduledFuture<*>? = null

    /** Адрес и порт для измерения задержки. */
    private var target: InetSocketAddress? = null

    /** Признак начатой остановки службы. */
    @Volatile private var closing = false

    /** Физическая сеть для передачи трафика VPN. */
    @Volatile private var underlying: Network? = null

    /**
     * Подготовить уведомление с командой отключения.
     *
     * @param text Текущее состояние подключения.
     * @return Уведомление работающей службы.
     */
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

    /**
     * Обновить экран, уведомление и плитку VPN.
     *
     * @param status Новое состояние сеанса.
     */
    private fun publish(status: Status) {
        if (closing && status.running) return
        state = status
        if (status.running)
            getSystemService(NotificationManager::class.java).notify(7, notification(status.title))
        TileService.requestListeningState(this, ComponentName(this, Quick::class.java))
    }

    /**
     * Обработать команду запуска или остановки.
     *
     * @param intent Команда службы.
     * @param flags Флаги Android.
     * @param id Номер запроса запуска.
     * @return Режим без автоматического перезапуска.
     */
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

    /** Загрузить профиль, запустить ядро и назначить проверку выхода. */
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

    /** Подготовить каталоги и однократно настроить libbox. */
    private fun initializeEngine() {
        if (initialized) return
        // Каталог на месте файла отчёта не даёт libbox сохранить конфигурацию с паролем.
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

    /** Подписаться на суммарные счётчики трафика. */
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

    /**
     * Создать интерфейс VPN для двух семейств адресов.
     *
     * @return Открытый файловый дескриптор для ядра.
     */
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

    /**
     * Применить новую физическую сеть и запланировать проверку.
     *
     * @param network Доступная сеть или null при потере связи.
     */
    internal fun networkChanged(network: Network?) {
        underlying = network
        serial.execute {
            if (closing || tunnel == null) return@execute
            runCatching { setUnderlyingNetworks(network?.let { arrayOf(it) }) }
            publish(Status(true, if (network == null) "Нет сети" else "Проверка выхода…"))
            schedule(2)
        }
    }

    /**
     * Заменить запланированную проверку выхода.
     *
     * @param seconds Задержка до проверки в секундах.
     */
    private fun schedule(seconds: Long) {
        monitor?.cancel(false)
        if (!closing) monitor = serial.schedule({ probe() }, seconds, TimeUnit.SECONDS)
    }

    /** Измерить задержку и обновить сведения о выходе. */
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

    /** Запросить однократное завершение VPN. */
    fun disconnect() {
        if (closing) return
        closing = true
        serial.execute { finishVpn("") }
    }

    /**
     * Освободить ресурсы сеанса и остановить службу.
     *
     * @param message Причина остановки или пустая строка.
     */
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

    /** Остановить VPN при отзыве разрешения. */
    override fun onRevoke() {
        disconnect()
    }

    /** Завершить соединение при уничтожении службы. */
    override fun onDestroy() {
        disconnect()
        super.onDestroy()
    }
}
