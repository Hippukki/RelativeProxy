// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.Application
import android.content.Intent
import androidx.compose.runtime.*
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.*
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.collectLatest

/** Системные запросы остаются в Activity, черновики и команды переживают поворот экрана. */
internal enum class DeviceAction {
    Vpn,
    Scan,
    OpenCatalog,
    AddTile,
    VpnSettings,
    Journal,
}

/**
 * Порядок разделов в нижней навигации и сохранённом состоянии.
 *
 * @property title Полное название раздела.
 * @property icon Ресурс значка в панели навигации.
 */
internal enum class Section(val title: String, val icon: Int) {
    Home("Обзор", R.drawable.ic_home),
    Profiles("Подключения", R.drawable.ic_box),
    Routes("Маршруты", R.drawable.ic_router),
    Traffic("Трафик", R.drawable.ic_stats),
}

/**
 * Состояние пользовательского процесса. Работающий VPN владеет отдельным снимком настроек.
 *
 * @property app Контекст приложения, общий для пересозданных окон.
 * @property saved Состояние навигации без профилей и реквизитов.
 */
internal class Client(private val app: Application, private val saved: SavedStateHandle) :
    AndroidViewModel(app) {
    /** Упакованный словарь читается один раз, независимо от трафика и обновлений V2Fly. */
    val groupStyles by lazy {
        val source = app.assets.open("group-styles.json").bufferedReader().use { it.readText() }
        GroupStyles(org.json.JSONObject(source))
    }

    val sheets = Sheets(viewModelScope)
    val requests = Channel<DeviceAction>(Channel.BUFFERED)
    val notices = Channel<String>(Channel.BUFFERED)
    var page by mutableStateOf(Section.entries.getOrNull(saved["page"] ?: 0) ?: Section.Home)
        private set

    var data by mutableStateOf(ClientSettings())
        private set

    var loaded by mutableStateOf(false)
        private set

    var unavailable by mutableStateOf(false)
        private set

    var status by mutableStateOf(Tunnel.state)
        private set

    var snapshot by mutableStateOf(Tunnel.snapshot, referentialEqualityPolicy())
        private set

    var installed by mutableStateOf<Map<String, String>>(emptyMap())
        private set

    var undoRoutes by mutableStateOf<ClientSettings?>(null)
    val checks = mutableStateMapOf<String, ExitReading>()
    var catalogNotice by mutableStateOf<String?>(null)
        private set

    var catalogVersion by mutableIntStateOf(0)
    var openedPeriod by mutableStateOf<TrafficPeriod?>(null)
    var trafficRange by mutableIntStateOf(2)
    var trafficBreakdown by mutableIntStateOf(0)
    var trafficDirection by mutableStateOf("proxy")
    var trafficProfile by mutableStateOf<String?>(null)
    var billingProfile by mutableStateOf<String?>(null)
    var refreshTraffic by mutableIntStateOf(0)
    var pendingStart: String? = null
    val applied
        get() = snapshot ?: data

    var plan by mutableStateOf<SessionPlan?>(null)
        private set

    /** Индекс следующего запуска нужен только при отложенных изменениях. */
    private var nextPlan by mutableStateOf<SessionPlan?>(null)

    /** Не показывать решение от предыдущей редакции, пока готовится новый индекс. */
    val savedPlan: SessionPlan?
        get() =
            if (pending) nextPlan?.takeIf { it.settings.revision == data.revision }
            else plan?.takeIf { it.settings.revision == applied.revision }

    /** Избранное не меняет трафик. Отмена всех правок возвращает прежний план с новой ревизией. */
    val pending by derivedStateOf {
        val active = snapshot
        active != null && active.revision != data.revision && !active.sameSessionSettings(data)
    }
    private var confirmingStart = false
    val context
        get() = app

    private var nextRefresh = 0L
    private var nextCatalogCheck = 0L

    init {
        reload()
        // Один план на ревизию, в том числе при возврате на обзор из других разделов.
        viewModelScope.launch {
            snapshotFlow { applied to data.takeIf { pending } }
                .collectLatest { (active, next) ->
                    if (plan?.settings?.revision != active.revision)
                        plan =
                            nextPlan?.takeIf { it.settings.revision == active.revision }
                                ?: withContext(Dispatchers.Default) { SessionPlan(active) }
                    nextPlan = next?.let { withContext(Dispatchers.Default) { SessionPlan(it) } }
                }
        }
        viewModelScope.launch {
            Tunnel.statuses.collect { applySession(it, Tunnel.snapshot) }
        }
        viewModelScope.launch {
            installed =
                withContext(Dispatchers.IO) {
                    val manager = app.packageManager
                    manager
                        .queryIntentActivities(
                            Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER),
                            0,
                        )
                        .filter { it.activityInfo.packageName != app.packageName }
                        .associate {
                            it.activityInfo.packageName to it.loadLabel(manager).toString()
                        }
                }
        }
    }

    /** UI сверяет каждый замер с ревизией настроек сеанса, которую использует ядро. */
    fun applySession(state: Status, active: ClientSettings?) {
        if (state.running != status.running) checks.clear()
        status = state
        snapshot = active.takeIf { state.running }
        if (!state.running) refreshTraffic++
    }

    /** Сетевые ошибки показываются без адресов и реквизитов. */
    fun launch(action: suspend () -> Unit): Job = viewModelScope.launch {
        val origin = sheets.current
        try {
            action()
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (error: Exception) {
            if (origin != null && origin === sheets.current) origin.error = error.forUser()
            else say(error.forUser())
        }
    }

    /** Передать короткое сообщение следующему активному окну. */
    fun say(message: String) {
        notices.trySend(message)
    }

    /** Сохранить открытый раздел без данных формы. */
    fun go(section: Section) {
        saved["page"] = section.ordinal
        page = section
    }

    /** Открыть архив нужного профиля с началом периода из карточки обзора. */
    fun openPackage(period: TrafficPeriod) {
        openedPeriod = period
        trafficRange = 2
        trafficProfile = period.profile
        billingProfile = period.profile
        trafficDirection = "proxy"
        go(Section.Traffic)
    }

    /** Запросить у Activity разрешение или переход к системному экрану. */
    fun system(action: DeviceAction) {
        requests.trySend(action)
    }

    /** Загрузить настройки. Если чтение не удалось, запретить запись поверх исходного файла. */
    fun reload() = launch {
        loaded = false
        try {
            data = withContext(Dispatchers.IO) { Vault.load(app) }
            unavailable = false
        } catch (error: Exception) {
            journal.error("VaultReadFailed", error)
            unavailable = true
        } finally {
            loaded = true
        }
    }

    /** Удалить повреждённое хранилище только с подтверждения при отключённом VPN. */
    suspend fun reset() {
        requireIdle()
        if (
            !sheets.confirm(
                "Сбросить хранилище?",
                "Все локальные профили и правила будут удалены.",
                "Сбросить",
            )
        )
            return
        requireIdle()
        withContext(Dispatchers.IO) { Vault.reset(app) }
        data = ClientSettings()
        undoRoutes = null
        checks.clear()
        unavailable = false
        go(Section.Home)
    }

    /** Остановить сценарий, если он требует изменения реквизитов работающего сеанса. */
    fun requireIdle() {
        if (Tunnel.state.running) throw DisplayIssue("Сначала отключите VPN.")
    }

    /** Атомарная замена в Vault также сверяет ревизию после возвращения из вложенных форм. */
    suspend fun save(next: ClientSettings, deferred: Boolean = false) {
        if (!deferred) requireIdle()
        if (sheets.writing || unavailable || !loaded || next.revision != data.revision)
            throw DisplayIssue("Настройки изменились. Откройте редактор заново.")
        if (next == data) return
        sheets.writing = true
        try {
            val result = withContext(NonCancellable + Dispatchers.IO) { Vault.save(app, next) }
            val changed = data.replacedServers(result)
            checks.keys.removeAll(changed)
            if (
                changed.isNotEmpty() ||
                    data.activeId != result.activeId ||
                    data.single != result.single
            )
                undoRoutes = null
            data = result
            refreshTraffic++
        } catch (error: Exception) {
            journal.error("VaultWriteFailed", error)
            throw DisplayIssue("Не удалось сохранить данные в защищённом хранилище.")
        } finally {
            sheets.writing = false
        }
        launch { updateCatalogNotice() }
    }

    /** Автоматические запросы выполняются только для видимого приложения. */
    suspend fun foreground() = coroutineScope {
        while (isActive) {
            val now = System.currentTimeMillis() / 1000
            if (loaded && !unavailable && !sheets.writing) {
                if (now >= nextCatalogCheck) {
                    nextCatalogCheck = now + 60
                    launch { refreshCatalog(false) }
                }
                if (
                    page == Section.Home &&
                        sheets.current == null &&
                        !status.running &&
                        now >= nextRefresh
                ) {
                    val source = data.subscriptions.find { SubscriptionClient.due(it, now) }
                    nextRefresh = now + if (source == null) 60 else 5
                    if (source != null) {
                        try {
                            updateSubscription(source, automatic = true)
                        } catch (cancelled: CancellationException) {
                            throw cancelled
                        } catch (_: Exception) {
                            journal.warning("SubscriptionFailed")
                        }
                    }
                }
            }
            delay(1000)
        }
    }

    /** Загрузить выпуск для поиска без замены закреплённых адресов. */
    suspend fun refreshCatalog(manual: Boolean) {
        val result =
            withContext(Dispatchers.IO) {
                runCatching { catalogs.refresh(System.currentTimeMillis() / 1000, manual) }
            }
        if (manual)
            say(
                when (result.getOrNull()) {
                    true -> catalogs.result
                    false -> "Проверка уже идёт или прошла менее 30 секунд назад."
                    null -> "Каталог недоступен. Назначения сохранены."
                }
            )
        catalogVersion++
        updateCatalogNotice()
    }

    /** Показывать результат сравнения только для проверенной редакции настроек. */
    suspend fun updateCatalogNotice() {
        val original = data
        val message =
            withContext(Dispatchers.Default) {
                runCatching { catalogs.notice(original) }.getOrNull()
            }
        if (original.revision == data.revision) catalogNotice = message
    }

    /** Подтвердить остановку именно текущего сеанса, включая вызов из плитки и уведомления. */
    fun disconnect() = launch {
        if (!Tunnel.state.running) return@launch
        val expected = Tunnel.snapshot
        if (
            sheets.confirm(
                "Отключить VPN?",
                "Все маршруты остановятся. Без системной блокировки приложения вернутся к обычной сети. " +
                    "При включённой блокировке соединений без VPN доступ может пропасть.",
                "Отключить",
            )
        ) {
            if (expected === Tunnel.snapshot) Tunnel.stop(app)
            else say("Состояние VPN изменилось. Проверьте текущий сеанс.")
        }
    }

    /**
     * Одно подтверждение, даже если пользователь повторно нажал кнопку во время подготовки плана.
     */
    fun connect(restart: Boolean = false) = launch {
        if (
            sheets.writing ||
                unavailable ||
                !loaded ||
                confirmingStart ||
                pendingStart != null ||
                sheets.current != null
        )
            return@launch
        if (restart && !pending || !restart && Tunnel.state.running) return@launch
        confirmingStart = true
        try {
            confirmStart(restart)
        } finally {
            confirmingStart = false
        }
    }

    /** Переподключать можно только тот сеанс, для которого пользователь увидел предупреждение. */
    private suspend fun confirmStart(restart: Boolean) {
        val profile = data.current
        val expected = if (restart) snapshot else Tunnel.snapshot
        val next = data
        if (profile == null && (!data.managed || data.single)) {
            if (data.connections.isEmpty()) addConnection() else go(Section.Profiles)
            return
        }
        if (
            data.single &&
                data.subscriptions
                    .find { it.id == profile?.source }
                    ?.expired(System.currentTimeMillis() / 1000) == true
        )
            throw DisplayIssue("Подписка истекла. Обновите её или выберите другое подключение.")
        val plan =
            savedPlan?.takeIf { it.settings.revision == next.revision }
                ?: withContext(Dispatchers.Default) { SessionPlan(next) }
        if (sheets.current != null || next.revision != data.revision) return
        val text = (if (restart) "Текущие соединения прервутся. " else "") + connectionPrompt(plan)
        val title =
            when {
                restart -> "Переподключить VPN?"
                data.single -> "Подключить «" + profile?.name + "»?"
                else -> "Подключить по правилам?"
            }
        if (!sheets.confirm(title, text, if (restart) "Переподключить" else "Подключить")) return
        if (data.revision != next.revision || expected !== Tunnel.snapshot)
            throw DisplayIssue("Сеанс изменился. Проверьте настройки ещё раз.")
        if (restart) Tunnel.reconnect(app, checkNotNull(expected), next.revision)
        else if (!Tunnel.state.running) {
            pendingStart = next.revision
            system(DeviceAction.Vpn)
        }
    }

    /** Перечислить предупреждения об оплате, незащищённом входе и системных исключениях. */
    private fun connectionPrompt(plan: SessionPlan): String = buildString {
        val settings = plan.settings
        val mode =
            if (settings.single) settings.current?.server?.description ?: "выбранный профиль"
            else "маршрутизация по правилам"
        append("Android создаст локальный VPN. Используется $mode. ")
        append(
            "Для проверки выходов и DNS применяется Cloudflare. HTTP-прокси передают только TCP."
        )

        val stopped = plan.routes.filter { it.servers.isEmpty() && !it.allowDirect }
        if (stopped.isNotEmpty()) {
            val names = stopped.joinToString { plan.groupsById.getValue(it.id).name }
            append("\n\nНет разрешённого выхода. Остановятся маршруты · $names.")
        }
        if (plan.servers.values.any { it.scheme == "http" })
            append("\n\nHTTP передаёт логин и пароль прокси без шифрования.")
        if (settings.excludedApps.isNotEmpty()) {
            val outside = settings.excludedApps.joinToString { installed[it] ?: it }
            append("\n\nВне системного VPN · $outside. ")
            append(status.exclusionNotice())
        }
        val unresolved =
            settings.groups.sumOf { group -> group.items.count { it.kind == "windows" } }
        if (unresolved > 0)
            append(
                "\n\nНеактивных правил Windows — $unresolved. Назначьте приложения в «Маршрутах»."
            )
    }
}

/** Сравнить применяемые настройки без номера записи, флажков избранного и снимка для отката. */
private fun ClientSettings.sameSessionSettings(other: ClientSettings): Boolean =
    activeId == other.activeId &&
        single == other.single &&
        groups == other.groups &&
        pools == other.pools &&
        rest == other.rest &&
        limits == other.limits &&
        excludedApps == other.excludedApps &&
        catalog == other.catalog &&
        subscriptions == other.subscriptions &&
        connections.size == other.connections.size &&
        connections.indices.all { i ->
            val old = connections[i]
            val current = other.connections[i]
            old == current || old.copy(favorite = current.favorite) == current
        }
