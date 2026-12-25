// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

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
        internal var state = Status()
            private set

        /** Источник показателей трафика текущего подключения. */
        @Volatile
        internal var meter: Meter? = null
            private set

        /** Наблюдавшиеся ответы доступны интерфейсу только до отключения. */
        @Volatile
        internal var tracker: ConnectionTracker? = null
            private set

        /** Снимок активного сеанса до явного переподключения. */
        @Volatile
        internal var snapshot: ClientSettings? = null
            private set

        /** Проверить конфигурацию без изменения работающего VPN. */
        internal fun validatePlan(context: Context, plan: SessionPlan, ready: (Boolean) -> Unit) {
            serial.execute {
                val success =
                    runCatching {
                            BoxEnvironment.initialize(context.applicationContext)
                            Libbox.checkConfig(
                                managedConfig(plan.servers, plan.routes, ProbePort())
                            )
                        }
                        .isSuccess
                ready(success)
            }
        }

        /** Последовательный исполнитель операций VPN. */
        private val serial = Executors.newSingleThreadScheduledExecutor()

        /** Проверить сервер в очереди службы, не допуская двух одновременных экземпляров libbox. */
        internal fun test(context: Context, spec: ServerSpec, result: (ExitReading) -> Unit) =
            serial.submit {
                val reading =
                    try {
                        if (state.running) ExitReading()
                        else BoxEnvironment.checkProfile(context.applicationContext, spec)
                    } catch (_: Exception) {
                        ExitReading()
                    } catch (_: LinkageError) {
                        ExitReading()
                    }
                result(reading)
            }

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
    private var stats: EngineControl? = null

    /** Управление выходами текущей сессии. */
    private var runtime: ManagedRuntime? = null

    /** Дескриптор открытого VPN-интерфейса. */
    private var tunnel: ParcelFileDescriptor? = null

    /** Запланированная проверка выхода. */
    private var monitor: ScheduledFuture<*>? = null

    /** Адрес и порт для измерения задержки. */
    private var target: InetSocketAddress? = null

    /** Число успешных проверок выхода за сеанс. */
    private var checksPassed = 0

    /** Число сбоев проверки выхода за сеанс. */
    private var checksFailed = 0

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
        journal.startSession()
        publish(Status(true, "Подключение…"))
        serial.execute { connect() }
        return START_NOT_STICKY
    }

    /** Загрузить профиль, запустить ядро и назначить проверку выхода. */
    private fun connect() {
        val started = android.os.SystemClock.elapsedRealtime()
        var phase = "profile"
        var failureMessage = "Проверьте сохранённый профиль."
        try {
            val data = Vault.load(this)
            snapshot = data
            phase = "permission"
            require(prepare(this) == null)
            failureMessage = "Не удалось запустить сетевой модуль."
            phase = "engine"
            BoxEnvironment.initialize(this)
            if (closing) return
            val plan = if (data.managed) SessionPlan(data) else null
            val port = plan?.let { ProbePort() }
            val configuration =
                if (plan != null && port != null) {
                    managedConfig(plan.servers, plan.routes, port)
                } else {
                    val profile = requireNotNull(data.activeProfile)
                    failureMessage =
                        "Не удалось определить адрес сервера. Проверьте сеть и имя прокси."
                    phase = "resolve"
                    val ip =
                        InetAddress.getAllByName(profile.host).filter(::legalIp).minByOrNull {
                            it.address.size
                        } ?: error("DNS")
                    target = InetSocketAddress(ip, profile.port)
                    val rules = data.effectiveRules
                    journal.routing(
                        profile.scheme,
                        rules,
                        if (ip.address.size == 4) 4 else 6,
                        profile.port,
                    )
                    config(profile, ip, rules)
                }
            failureMessage = "Ядро отклонило конфигурацию. Проверьте параметры подключений."
            phase = "engine"
            Libbox.checkConfig(configuration)
            journal.info("ConfigChecked")
            val handler = Platform(this, ::openInterface, ::networkChanged, ::disconnect)
            platform = handler
            val box = Libbox.newCommandServer(handler, handler)
            server = box
            failureMessage =
                "Не удалось открыть VPN. Проверьте разрешение и другие VPN на устройстве."
            phase = "interface"
            box.start()
            box.startOrReloadService(configuration, OverrideOptions())
            check(java.io.File(filesDir, "configuration.json").isDirectory)
            check(tunnel != null)
            if (closing) return
            journal.info("TunnelReady", "ms=${android.os.SystemClock.elapsedRealtime() - started}")
            tracker = if (plan != null) ConnectionTracker() else null
            startTrafficMeter()
            if (plan != null && port != null)
                runtime = ManagedRuntime(plan, port, requireNotNull(stats))
            publish(Status(true, "Проверка выхода…"))
            schedule(1)
        } catch (e: Exception) {
            journal.error("VpnStartFailed", e, "phase=$phase")
            finishVpn(failureMessage)
        } catch (e: LinkageError) {
            journal.error("VpnStartFailed", e, "phase=$phase")
            finishVpn("Сетевой модуль несовместим с этим устройством.")
        }
    }

    /** Подписаться на счётчики трафика и журнал ядра. */
    private fun startTrafficMeter() {
        runCatching {
                val client =
                    EngineControl(tracker?.let { local -> { batch -> local.consume(batch) } })
                client.connect()
                stats = client
                meter = client.meter
            }
            .onFailure { journal.error("MeterStartFailed", it) }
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
            val capabilities =
                network?.let {
                    getSystemService(ConnectivityManager::class.java).getNetworkCapabilities(it)
                }
            val type =
                when {
                    network == null -> "offline"
                    capabilities?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true -> "wifi"
                    capabilities?.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) == true ->
                        "cellular"
                    capabilities?.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) == true ->
                        "ethernet"
                    else -> "other"
                }
            runtime?.resetNetwork()
            if (network == null) journal.warning("NetworkLost")
            else journal.info("NetworkChanged", "type=$type")
            runCatching { setUnderlyingNetworks(network?.let { arrayOf(it) }) }
                .onFailure { journal.error("NetworkUpdateFailed", it) }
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
        runtime?.let { active ->
            try {
                val next = active.tick()
                if (state != next) publish(next)
                schedule(1)
            } catch (e: Exception) {
                journal.error("ControlFailed", e)
                publish(
                    Status(
                        true,
                        "Не удалось проверить выходы",
                        detail = "Повторная проверка через 5 секунд.",
                    )
                )
                schedule(5)
            }
            return
        }
        val started = android.os.SystemClock.elapsedRealtime()
        val latency = measureProxyLatency(target)
        if (latency == "—") journal.warning("LatencyUnavailable")
        try {
            val result = readExitStatus(latency)
            if (closing) return
            checksPassed++
            journal.info(
                "ProbeOk",
                "ms=${android.os.SystemClock.elapsedRealtime() - started} " +
                    "probesOk=$checksPassed probesFailed=$checksFailed next_ms=60000",
            )
            publish(result)
            schedule(60)
        } catch (e: Exception) {
            if (closing) return
            checksFailed++
            journal.error(
                "ProbeFailed",
                e,
                "ms=${android.os.SystemClock.elapsedRealtime() - started} " +
                    "probesOk=$checksPassed probesFailed=$checksFailed next_ms=15000",
            )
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
        meter?.totals()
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
        runtime?.close()
        runtime = null
        stats?.close()
        runCatching { server?.closeService() }
        runCatching { server?.close() }
        runCatching { platform?.release() }
        runCatching { tunnel?.close() }
        platform = null
        server = null
        stats = null
        tunnel = null
        meter = null
        tracker = null
        snapshot = null
        journal.info("Stopped", "probesOk=$checksPassed probesFailed=$checksFailed")
        publish(Status(detail = message))
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    /** Остановить VPN при отзыве разрешения. */
    override fun onRevoke() {
        journal.warning("PermissionRevoked")
        disconnect()
    }

    /** Завершить соединение при уничтожении службы. */
    override fun onDestroy() {
        disconnect()
        super.onDestroy()
    }
}
