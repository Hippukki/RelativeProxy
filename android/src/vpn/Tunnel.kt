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
import android.content.pm.PackageManager
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.VpnService
import android.os.ParcelFileDescriptor
import android.service.quicksettings.TileService
import io.nekohasekai.libbox.*
import java.time.LocalDate
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow

/** Служба управления VPN и сетевым ядром Android. */
class Tunnel : VpnService() {
    companion object {
        /** Действие остановки VPN. */
        const val STOP = "app.relativeproxy.STOP"

        /** Переход на экран подтверждения отключения из плитки и уведомления. */
        const val REVIEW_STOP = "app.relativeproxy.REVIEW_STOP"

        /** Идентификатор канала уведомлений. */
        private const val CHANNEL = "vpn"

        /** Последнее опубликованное состояние VPN. */
        private val mutableStatus = MutableStateFlow(Status())
        internal val statuses = mutableStatus.asStateFlow()
        internal val state
            get() = statuses.value

        private const val RESTART = "app.relativeproxy.RESTART"
        private const val PREVIOUS = "previousRevision"
        private const val NEXT = "nextRevision"

        /** Перезапуск разрешён только для подтверждённого пользователем сеанса. */
        internal fun reconnect(context: Context, expected: ClientSettings, revision: String) {
            if (!state.running || snapshot !== expected) throw DisplayIssue("Сеанс уже изменился.")
            context.startService(
                Intent(context, Tunnel::class.java)
                    .setAction(RESTART)
                    .putExtra(PREVIOUS, expected.revision)
                    .putExtra(NEXT, revision)
            )
        }

        /** Начало сеанса по монотонным часам Android в миллисекундах или ноль после остановки. */
        @Volatile
        internal var startedAt = 0L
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
                val success = runCatching {
                    BoxEnvironment.initialize(context.applicationContext)
                    Libbox.checkConfig(managedConfig(plan.servers, plan.routes, ProbePort()))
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

        /** Запросить подключение ровно один раз, не отменяя уже работающий VPN. */
        fun start(context: Context, revision: String) {
            if (!state.running)
                context.startForegroundService(
                    Intent(context, Tunnel::class.java).putExtra(NEXT, revision)
                )
        }

        /** Отправить подтверждённое отключение без риска случайно запустить VPN. */
        fun stop(context: Context) {
            if (state.running)
                context.startService(Intent(context, Tunnel::class.java).setAction(STOP))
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

    /** Локальный счётчик активного сеанса, независимый от состояния окна. */
    private var traffic: TrafficMeter? = null

    /** Один сигнал о недоступности дневного файла до восстановления записи. */
    private var writeFailed = false

    /** Признак начатой остановки службы. */
    @Volatile private var closing = false

    /** Обычное отключение и отзыв прав отменяют ещё не начавшийся перезапуск. */
    private var restartRevision: String? = null

    /** Неприменённые исключения из-за отсутствующих на устройстве приложений. */
    @Volatile private var inactiveExclusions: Set<String> = emptySet()

    /** Физическая сеть для передачи трафика VPN. */
    @Volatile private var underlying: Network? = null

    /**
     * Подготовить уведомление с командой отключения.
     *
     * @param detail Подробности без имён серверов, групп и адресов.
     * @param text Текущее состояние подключения.
     * @return Уведомление работающей службы.
     */
    private fun notification(text: String, detail: String? = null): Notification {
        val content =
            PendingIntent.getActivity(
                this,
                0,
                Intent(this, Main::class.java),
                PendingIntent.FLAG_IMMUTABLE,
            )
        val stop =
            PendingIntent.getActivity(
                this,
                1,
                Intent(this, Main::class.java).setAction(REVIEW_STOP),
                PendingIntent.FLAG_IMMUTABLE,
            )
        return Notification.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.mark)
            .setContentTitle("Relative Proxy")
            .setContentText(text)
            .apply { if (detail != null) setStyle(Notification.BigTextStyle().bigText("$text\n$detail")) }
            .setOngoing(true)
            .setVisibility(Notification.VISIBILITY_PRIVATE)
            .setOnlyAlertOnce(true)
            .setContentIntent(content)
            .setCategory(Notification.CATEGORY_SERVICE)
            .addAction(Notification.Action.Builder(null, "Отключить", stop).build())
            .build()
    }

    /**
     * Обновить экран, уведомление и плитку VPN.
     *
     * @param value Новое состояние сеанса до учёта системной блокировки.
     */
    private fun publish(value: Status) {
        if (closing && value.running) return
        val status = systemState(value)
        if (state == status) return
        if (status.running != state.running)
            startedAt = if (status.running) android.os.SystemClock.elapsedRealtime() else 0L
        mutableStatus.value = status
        if (status.running)
            getSystemService(NotificationManager::class.java)
                .notify(7, notification(status.title, status.notificationDetail()))
        TileService.requestListeningState(this, ComponentName(this, Quick::class.java))
    }

    /**
     * Запрашивать системную политику в активной службе, в том числе после её изменения в Android.
     */
    private fun systemState(status: Status): Status =
        if (!status.running) status
        else
            status.copy(
                lockdown = runCatching { isLockdownEnabled }.getOrNull(),
                inactiveExclusions = inactiveExclusions,
            )

    /**
     * Обработать команду запуска или остановки.
     *
     * @param intent Команда службы.
     * @param flags Флаги Android.
     * @param id Номер запроса запуска.
     * @return Режим без автоматического перезапуска.
     */
    override fun onStartCommand(intent: Intent?, flags: Int, id: Int): Int {
        if (intent?.action == RESTART) {
            if (
                state.running &&
                    !closing &&
                    snapshot?.revision == intent.getStringExtra(PREVIOUS) &&
                    snapshot != null
            ) {
                requestClose(restart = intent.getStringExtra(NEXT) ?: return START_NOT_STICKY)
            }
            return START_NOT_STICKY
        }
        if (intent?.action == STOP) {
            requestClose()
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
        val revision = intent?.getStringExtra(NEXT)
        serial.execute { if (!closing) connect(revision) }
        return START_NOT_STICKY
    }

    /** Загрузить профиль, запустить ядро и назначить проверку выхода. */
    private fun connect(expectedRevision: String? = null) {
        val started = android.os.SystemClock.elapsedRealtime()
        var phase = "profile"
        var failureMessage = "Проверьте сохранённый профиль."
        try {
            val data = Vault.load(this)
            if (expectedRevision != null && data.revision != expectedRevision) {
                requestClose("Настройки изменились. Подтвердите новое подключение.")
                return
            }
            snapshot = data
            phase = "permission"
            require(prepare(this) == null)
            failureMessage = "Не удалось запустить сетевой модуль."
            phase = "engine"
            BoxEnvironment.initialize(this)
            if (closing) return
            val plan = SessionPlan(data)
            val port = ProbePort()
            val today = LocalDate.now()
            val initial =
                Vault.traffic(this)
                    .prepare(data.limits.filter { it.profile in plan.servers }, today)
            writeFailed = initial.any { it.unavailable }
            val budget = TrafficMeter(plan, initial, today)
            traffic = budget
            val configuration = managedConfig(plan.servers, plan.routes, port)
            failureMessage = "Ядро отклонило конфигурацию. Проверьте параметры подключений."
            phase = "engine"
            Libbox.checkConfig(configuration)
            journal.info("ConfigChecked")
            val handler =
                Platform(this, ::openInterface, ::networkChanged) {
                    requestClose(fromEngine = true)
                }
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
            startTrafficMeter(plan, port, budget)
            publish(Status(true, "Проверка выхода…"))
            schedule(1)
        } catch (error: Exception) {
            journal.error("VpnStartFailed", error, "phase=$phase")
            requestClose(failureMessage)
        } catch (error: LinkageError) {
            journal.error("VpnStartFailed", error, "phase=$phase")
            requestClose("Сетевой модуль несовместим с этим устройством.")
        }
    }

    /** Дождаться исходного снимка до открытия любого ограниченного выхода. */
    private fun startTrafficMeter(plan: SessionPlan, port: ProbePort, budget: TrafficMeter) {
        val ready = CountDownLatch(1)
        val local = ConnectionTracker { flow, up, down ->
            if (budget.add(flow, up, down, LocalDate.now()) && !closing) serial.execute { probe() }
        }
        tracker = local
        val client =
            EngineControl(
                receive = { batch ->
                    local.consume(batch)
                    if (batch.reset) ready.countDown()
                },
                onFailure = {
                    if (!closing)
                        serial.execute {
                            runtime?.stopMetered()
                            journal.warning("MeterDisconnected")
                            probe()
                        }
                },
            )
        stats = client
        client.connect()
        check(ready.await(8, TimeUnit.SECONDS))
        meter = client.meter
        runtime = ManagedRuntime(plan, port, client, budget)
    }

    /**
     * Сохранить только дневные суммы. Сеть и интерфейс не записывают данные независимо друг от
     * друга.
     */
    private fun flushTraffic() {
        val archive = Vault.traffic(this)
        for (day in traffic?.drain().orEmpty()) {
            try {
                archive.add(day)
            } catch (error: Exception) {
                if (!writeFailed) journal.error("TrafficWriteFailed", error)
                writeFailed = true
                runtime?.stopMetered()
            }
            for (mark in day.alerts) warn(mark.substringBefore('/'))
        }
    }

    /**
     * Показать системное предупреждение без адреса, реквизитов и названия профиля на
     * заблокированном экране.
     */
    private fun warn(id: String) {
        val limit = snapshot?.limits?.find { it.profile == id } ?: return
        journal.warning("TrafficWarning", "code=" + limit.warn)
        val message = limit.warningText()
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(
            NotificationChannel(
                "traffic",
                "Предупреждения о расходе",
                NotificationManager.IMPORTANCE_DEFAULT,
            )
        )
        val action =
            PendingIntent.getActivity(
                this,
                2,
                Intent(this, Main::class.java).putExtra("showTraffic", true),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
            )
        runCatching {
            manager.notify(
                "traffic-" + id,
                8,
                Notification.Builder(this, "traffic")
                    .setSmallIcon(R.drawable.mark)
                    .setContentTitle("Расход пакета · ${limit.warn}%")
                    .setContentText(message)
                    .setStyle(Notification.BigTextStyle().bigText(message))
                    .setContentIntent(action)
                    .setAutoCancel(true)
                    .setVisibility(Notification.VISIBILITY_PRIVATE)
                    .build(),
            )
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
        val missing = mutableSetOf<String>()
        for (excluded in snapshot?.excludedApps.orEmpty()) {
            require(excluded != packageName)
            try {
                builder.addDisallowedApplication(excluded)
            } catch (_: PackageManager.NameNotFoundException) {
                missing.add(excluded)
            }
        }
        inactiveExclusions = missing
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
            val capabilities = network?.let {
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

    /**
     * Сначала остановить направления с исчерпанным лимитом, затем обновить состояние и запись
     * истории.
     */
    private fun probe() {
        if (closing || tunnel == null) return
        val active = runtime ?: return
        try {
            val previouslyFailed = writeFailed
            val current = active.tick()
            flushTraffic()
            val enforced = if (!previouslyFailed && writeFailed) active.tick() else current
            val next =
                if (writeFailed)
                    enforced.copy(
                        detail =
                            "Архив не прочитан или не записан. Проверьте свободное место и переподключитесь. Ограниченные выходы могут быть остановлены."
                    )
                else enforced
            if (state.capped != next.capped && next.capped.isNotEmpty())
                journal.warning("TrafficStopped")
            val previous = state
            publish(next)
            if (state != previous) meter?.totals()
            schedule(1)
        } catch (error: Exception) {
            journal.error("ControlFailed", error)
            // Без управления выходами нельзя гарантировать остановку пакета. Дескриптор VPN
            // остаётся у службы.
            runCatching { server?.closeService() }
            publish(
                Status(
                    true,
                    "Сетевой модуль недоступен",
                    detail = "Передача остановлена. Переподключите VPN.",
                    revision = snapshot?.revision,
                    decisions =
                        snapshot?.allGroups.orEmpty().associate {
                            it.id to
                                RouteDecision(
                                    ExitRoute.BLOCK,
                                    "Сетевой модуль недоступен. Переподключите VPN.",
                                )
                        },
                )
            )
        }
    }

    /**
     * Завершение ядра само может вызвать обратный вызов остановки. Он не должен отменять заказанное
     * переподключение, а явная остановка и отзыв разрешения должны.
     */
    @Synchronized
    private fun requestClose(
        message: String = "",
        restart: String? = null,
        fromEngine: Boolean = false,
    ) {
        if (closing) {
            if (!fromEngine && restart == null) restartRevision = null
            return
        }
        restartRevision = restart
        if (restart != null) publish(Status(true, "Переподключение…"))
        closing = true
        serial.execute { finishVpn(message) }
    }

    /**
     * Освободить ресурсы сеанса и остановить службу.
     *
     * @param message Причина остановки или пустая строка.
     */
    private fun finishVpn(message: String) {
        monitor?.cancel(false)
        runtime?.close()
        if (runtime != null) Thread.sleep(300)
        runtime = null
        stats?.close()
        flushTraffic()
        runCatching { Vault.traffic(this).flush() }
        traffic = null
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
        inactiveExclusions = emptySet()
        underlying = null
        writeFailed = false
        journal.info("Stopped")
        if (message.isEmpty() && restartAfterClose()) return
        publish(Status(detail = message))
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    /** Проверяем запрос под тем же замком уже после закрытия TUN и записи счётчиков. */
    @Synchronized
    private fun restartAfterClose(): Boolean {
        val version = restartRevision ?: return false
        restartRevision = null
        if (prepare(this) != null) return false
        closing = false
        startedAt = android.os.SystemClock.elapsedRealtime()
        journal.startSession()
        publish(Status(true, "Подключение…"))
        serial.execute { if (!closing) connect(version) }
        return true
    }

    /** Остановить VPN при отзыве разрешения. */
    override fun onRevoke() {
        requestClose()
        journal.warning("PermissionRevoked")
    }

    /** Завершить соединение при уничтожении службы. */
    override fun onDestroy() {
        requestClose()
        super.onDestroy()
    }
}
