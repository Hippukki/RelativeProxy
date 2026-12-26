// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.pm.PackageManager
import android.net.VpnService
import android.os.*
import android.provider.Settings
import android.view.*
import android.widget.*
import java.util.Locale

/** Индекс экрана подключения. */
internal const val HOME_PAGE = 0

/** Индекс списка профилей. */
internal const val PROFILES_PAGE = 1

/** Индекс редактора маршрутов. */
internal const val ROUTES_PAGE = 2

/** Индекс сводки расхода и лимитов. */
internal const val TRAFFIC_PAGE = 3

/** Код запроса разрешения VPN. */
private const val REQUEST_VPN = 1

/** Код запроса доступа к камере. */
private const val REQUEST_CAMERA = 2

/** Код результата сканирования. */
private const val REQUEST_SCAN = 3

/** Код запроса уведомлений. */
private const val REQUEST_NOTIFICATIONS = 4

/** Код выбора документа с обновлением каталога. */
internal const val REQUEST_CATALOG = 5

/** Главное окно подключения, профилей и маршрутов Android. */
class Main : Activity() {
    /** Последний успешно сохранённый набор настроек. */
    internal var data = ClientSettings()
        private set

    /** Последние подтверждённые правила для следующего запуска. */
    internal val editing
        get() = data

    /** Действующий снимок сессии, если уже сохранены изменения для следующего подключения. */
    internal val applied
        get() = Tunnel.snapshot ?: data

    /** Последний согласованный набор до сохранения изменений. */
    internal var undoRoutes: ClientSettings? = null

    /** Последние ручные измерения на экране подключений. */
    internal val connectionChecks = mutableMapOf<String, ExitReading>()

    /** Текст поиска, сохраняемый при изменении избранного. */
    internal var connectionSearch = ""

    /** Показать только избранные серверы. */
    internal var onlyFavorites = false

    /** Страница списка подключений с нумерацией от нуля. */
    internal var connectionPage = 0

    /** Период экрана трафика. */
    internal var trafficRange = 2

    /** Направление расчётного месяца при наличии нескольких пакетов. */
    internal var billingProfile: String? = null

    /** Интервал активного пакета, с которого пользователь перешёл к графику. */
    internal var openedPeriod: TrafficPeriod? = null

    /** Текущая разбивка, общая для выбора периода и направления. */
    internal var trafficBreakdown = 0

    /** Локальный атлас и один фон для всех обновлений обзора. */
    internal val globeLayer by lazy {
        assets.open("globe.txt").bufferedReader().use { GlobeLayer(Globe(it)) }
    }

    /** Выбранное направление для детализации. */
    internal var trafficDirection = "proxy"

    /** Выбранный профиль либо отсутствие дополнительного фильтра. */
    internal var trafficProfile: String? = null

    /** Признак выполняющегося запроса поставщику. */
    internal var refreshing = false

    /** Следующая проверка расписания в секундах Unix. */
    private var nextRefresh = 0L

    /** Проверяем пропущенные обновления при возвращении на экран, отдельно от подписок. */
    private var nextCatalogCheck = 0L

    /** Текущий раздел. */
    private var page = HOME_PAGE

    /** Признак ошибки чтения хранилища. */
    private var vaultUnavailable = false

    /** Последнее показанное состояние VPN. */
    private var last = Status()

    /** Поле статистики трафика на главном экране. */
    private var counter: TextView? = null

    /** Координатор импорта с компьютера. */
    private val importer = ImportCoordinator(this)

    /** Планировщик обновлений в потоке интерфейса. */
    private val mainHandler = Handler(Looper.getMainLooper())

    /** Позиция прокрутки текущего раздела до обновления сетевого статуса. */
    private var contentScroll: ScrollView? = null

    /** Обновление строк без замены активного поля поиска. */
    internal var refreshProfiles: (() -> Unit)? = null

    /** Обновление остатков пакетов без пересоздания экрана. */
    internal var refreshBudgets: (() -> Unit)? = null

    /** Обновление результата, пока открыт диалог проверки действующих правил. */
    internal var refreshInspector: (() -> Unit)? = null

    /** Названия доступных приложений по имени пакета. */
    internal val installed by lazy {
        packageManager
            .queryIntentActivities(
                Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER),
                0,
            )
            .filter { it.activityInfo.packageName != packageName }
            .associate { it.activityInfo.packageName to it.loadLabel(packageManager).toString() }
    }

    /** Периодическое обновление состояния и счётчиков. */
    private val tick =
        object : Runnable {
            /** Обновить изменившиеся показатели и назначить следующий опрос. */
            override fun run() {
                val status = Tunnel.state
                val now = System.currentTimeMillis() / 1000
                if (!vaultUnavailable && now >= nextCatalogCheck) {
                    nextCatalogCheck = now + 60
                    refreshCatalog(false)
                }
                if (
                    page == HOME_PAGE &&
                        !refreshing &&
                        !status.running &&
                        !vaultUnavailable &&
                        hasWindowFocus() &&
                        now >= nextRefresh
                ) {
                    val due = data.subscriptions.find { SubscriptionClient.due(it, now) }
                    nextRefresh = now + if (due == null) 60 else 5
                    if (due != null) {
                        refreshing = true
                        checkSubscription(due, true)
                    }
                }
                if (last != status) updateStatus(status)
                if (status.running) refreshBudgets?.invoke()
                val meter = Tunnel.meter
                if (meter != null)
                    counter?.text =
                        "↓  " + formatTraffic(meter.down) + "      ↑  " + formatTraffic(meter.up)
                mainHandler.postDelayed(this, 800)
            }
        }

    /** Обновлять только разделы, в которых изменились показываемые данные. */
    private fun updateStatus(status: Status) {
        val previous = last
        last = status
        if (previous.running != status.running) connectionChecks.clear()
        refreshInspector?.invoke()
        if (vaultUnavailable) return
        when (page) {
            HOME_PAGE -> render(preservePosition = previous.running == status.running)
            PROFILES_PAGE -> refreshProfiles?.invoke()
            ROUTES_PAGE ->
                if (
                    previous.selections != status.selections ||
                        previous.running != status.running ||
                        previous.lockdown != status.lockdown
                )
                    render(preservePosition = true)
            TRAFFIC_PAGE ->
                if (
                    previous.capped != status.capped ||
                        previous.unavailable != status.unavailable ||
                        previous.running != status.running
                )
                    render(preservePosition = true)
        }
    }

    /**
     * Подобрать размерность счётчика трафика.
     *
     * @param bytes Объём данных в байтах.
     * @return Число с обозначением единицы измерения.
     */
    private fun formatTraffic(bytes: Long): String {
        val scale = if (bytes >= 1048576) 1048576 else 1024
        return String.format(
            Locale("ru"),
            "%.1f %s",
            bytes.toDouble() / scale,
            if (scale == 1024) "КБ" else "МБ",
        )
    }

    /**
     * Загрузить настройки и восстановить раздел.
     *
     * @param state Состояние до пересоздания экрана.
     */
    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        page = state?.getInt("page") ?: HOME_PAGE
        if (state == null && intent.getBooleanExtra("showTraffic", false)) page = TRAFFIC_PAGE
        if (Build.VERSION.SDK_INT >= 33)
            onBackInvokedDispatcher.registerOnBackInvokedCallback(
                android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT
            ) {
                if (page == HOME_PAGE) finish() else navigate(HOME_PAGE)
            }
        readSettings()
        if (state == null && intent.action == Tunnel.REVIEW_STOP) confirmDisconnect()
    }

    /** Повторное чтение не изменяет недоступные или повреждённые настройки. */
    private fun readSettings() {
        try {
            data = Vault.load(this)
            vaultUnavailable = false
        } catch (error: Exception) {
            journal.error("VaultReadFailed", error)
            vaultUnavailable = true
        }
        render()
    }

    /** Открыть расход из уведомления в уже запущенном приложении. */
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        if (intent.getBooleanExtra("showTraffic", false)) navigate(TRAFFIC_PAGE)
        if (intent.action == Tunnel.REVIEW_STOP) confirmDisconnect()
    }

    /**
     * Сохранить текущий раздел.
     *
     * @param out Системный контейнер состояния.
     */
    override fun onSaveInstanceState(out: Bundle) {
        out.putInt("page", page)
        super.onSaveInstanceState(out)
    }

    /** Индексация и сетевой запрос выполняются независимо от загрузки хранилища и VPN. */
    internal fun refreshCatalog(manual: Boolean) {
        kotlin.concurrent.thread(name = "catalog-refresh") {
            val result = runCatching { catalogs.refresh(System.currentTimeMillis() / 1000, manual) }
            runOnUiThread {
                if (isDestroyed || isFinishing) return@runOnUiThread
                if (manual)
                    say(
                        when (result.getOrNull()) {
                            true -> catalogs.result
                            false -> "Проверка уже идёт или прошла менее 30 секунд назад."
                            null -> "Каталог недоступен. Назначения сохранены."
                        }
                    )
                if (
                    (result.getOrDefault(false) || catalogs.notice(data) != null) &&
                        page == HOME_PAGE &&
                        hasWindowFocus()
                )
                    render(true)
            }
        }
    }

    /** Возобновить обновление экрана. */
    override fun onResume() {
        super.onResume()
        mainHandler.post(tick)
    }

    /** Приостановить опрос службы VPN. */
    override fun onPause() {
        mainHandler.removeCallbacks(tick)
        super.onPause()
    }

    /** Отменить незавершённый импорт. */
    override fun onDestroy() {
        importer.cancel()
        super.onDestroy()
    }

    /** Подтверждение из приложения, уведомления и системной плитки относится к одному сеансу. */
    internal fun confirmDisconnect() {
        if (!Tunnel.state.running) return
        val expected = Tunnel.snapshot
        confirm(
            "Отключить VPN?",
            "Все маршруты остановятся. Без системной блокировки приложения вернутся к обычной сети. " +
                "При включённой блокировке соединений без VPN доступ может пропасть.",
            "Отключить",
        ) {
            if (expected === Tunnel.snapshot) Tunnel.stop(this)
            else say("Состояние VPN изменилось. Проверьте текущий сеанс.")
        }
    }

    /** Вернуться на главный экран или выйти из окна. */
    @Deprecated("Системный вызов для Android 10–12")
    override fun onBackPressed() {
        if (page != HOME_PAGE) navigate(HOME_PAGE) else finish()
    }

    /**
     * Переключить раздел и обновить содержимое.
     *
     * @param destination Индекс целевого раздела.
     */
    internal fun navigate(destination: Int) {
        val changed = page != destination
        page = destination
        render()
        if (changed) contentScroll?.showSection()
    }

    /**
     * Показать краткое уведомление.
     *
     * @param text Сообщение пользователю.
     */
    internal fun say(text: String) = Toast.makeText(this, text, Toast.LENGTH_LONG).show()

    /**
     * Запросить согласие на действие.
     *
     * @param title Заголовок.
     * @param message Пояснение.
     * @param action Подпись кнопки.
     * @param yes Действие после согласия.
     */
    internal fun confirm(
        title: String,
        message: String,
        action: String = "Продолжить",
        yes: () -> Unit,
    ) {
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle(title)
                .setMessage(message)
                .setNegativeButton("Отмена", null)
                .setPositiveButton(action) { _, _ -> yes() }
        )
    }

    /**
     * Сохранить настройки и обновить экран с учётом отложенных изменений.
     *
     * @param value Предлагаемые данные.
     * @param deferred Разрешить сохранение для следующего запуска без изменения действующего VPN.
     * @return Истина после успешной записи.
     */
    internal fun save(value: ClientSettings, deferred: Boolean = false): Boolean {
        if (Tunnel.state.running && !deferred || vaultUnavailable) {
            say("Для изменения настроек отключите VPN.")
            return false
        }
        val saved =
            try {
                Vault.save(this, value)
            } catch (error: Exception) {
                journal.error("VaultWriteFailed", error)
                say("Не удалось сохранить данные в защищённом хранилище.")
                return false
            }
        val replaced = data.replacedServers(saved)
        connectionChecks.keys.removeAll(replaced)
        if (replaced.isNotEmpty() || data.activeId != saved.activeId || data.single != saved.single)
            undoRoutes = null
        data = saved
        render()
        return true
    }

    /** Построить текущий экран с учётом доступности хранилища. */
    private fun render(preservePosition: Boolean = false) {
        val previousOffset = if (preservePosition) contentScroll?.scrollY ?: 0 else 0
        refreshProfiles = null
        refreshBudgets = null
        last = Tunnel.state
        val root = FrameLayout(this)
        insets(root)
        val container = column()
        root.addView(
            container,
            FrameLayout.LayoutParams(
                minOf(resources.displayMetrics.widthPixels, dp(600)),
                Full,
                Gravity.CENTER_HORIZONTAL,
            ),
        )
        val scroll = container.add(ScrollView(this), height = 0, weight = 1f)
        contentScroll = scroll
        val body = column()
        body.setPadding(dp(16), dp(5), dp(16), dp(18))
        scroll.addView(body)
        renderHeader(body)
        counter = null
        if (vaultUnavailable) {
            renderVaultError(body)
        } else
            when (page) {
                PROFILES_PAGE -> renderProfiles(body)
                ROUTES_PAGE -> renderRoutes(body)
                TRAFFIC_PAGE -> renderTraffic(body)
                else -> {
                    val action = connectionAction()
                    counter = renderHome(body, action)
                    dockAction(container, scroll, action)
                }
            }
        if (!vaultUnavailable) navigation(container, page)
        setContentView(root)
        if (previousOffset > 0) scroll.post { scroll.scrollTo(0, previousOffset) }
    }

    /**
     * Добавить заголовок и кнопку навигации.
     *
     * @param body Контейнер экрана.
     */
    private fun renderHeader(body: LinearLayout) {
        val header = body.add(row())
        header.minimumHeight = dp(50)
        if (page == HOME_PAGE) {
            header.add(ImageView(this).apply { setImageResource(R.drawable.mark) }, dp(29), dp(29))
            header.add(label("Relative Proxy", 18, Text, true), 0, left = 8, weight = 1f)
        } else {
            header.add(label(sectionNames[page], 21, Text, true), 0, weight = 1f)
        }
        if (!vaultUnavailable && (page == HOME_PAGE || page == ROUTES_PAGE)) {
            header.add(
                iconAction(R.drawable.ic_search, "Проверить маршрут") { verifyRoute() },
                dp(48),
                dp(48),
            )
        }
        if (vaultUnavailable || page == HOME_PAGE)
            header.add(
                iconAction(R.drawable.ic_dots, "Настройки и справка") { options() },
                dp(48),
                dp(48),
            )
        else if (page == PROFILES_PAGE || page == ROUTES_PAGE) {
            val add =
                button(if (largeText) "" else "Добавить", true) {
                        if (page == PROFILES_PAGE) addConnection() else editGroup()
                    }
                    .icon(R.drawable.ic_plus, Deep)
            add.contentDescription =
                if (page == PROFILES_PAGE) "Добавить подключение" else "Добавить маршрут"
            if (largeText) add.setPadding(dp(15), dp(12), dp(15), dp(12))
            header.add(add, Auto, left = 5)
        } else {
            header.add(
                iconAction(R.drawable.ic_refresh, "Обновить статистику") { navigate(TRAFFIC_PAGE) },
                dp(48),
                dp(48),
            )
        }
    }

    /**
     * Предложить сброс недоступного хранилища с подтверждением.
     *
     * @param body Контейнер экрана.
     */
    private fun renderVaultError(body: LinearLayout) {
        body.section("Хранилище недоступно")
        body.note(
            "Не удалось проверить сохранённые настройки. Повторите чтение после разблокировки устройства. Сброс удалит профили и правила."
        )
        body.add(button("Повторить чтение", true) { readSettings() }, top = 12)
        if (Tunnel.state.running) body.add(button("Отключить VPN") { confirmDisconnect() }, top = 8)
        body.add(
            button("Сбросить данные", false, Rose) {
                if (!editable()) return@button
                confirm(
                    "Сбросить хранилище?",
                    "Все локальные профили и правила будут удалены.",
                    "Сбросить",
                ) {
                    try {
                        Vault.reset(this)
                        data = ClientSettings()
                        undoRoutes = null
                        connectionChecks.clear()
                        vaultUnavailable = false
                        navigate(HOME_PAGE)
                    } catch (error: Exception) {
                        journal.error("VaultWriteFailed", error)
                        say("Не удалось сбросить хранилище. Проверьте доступ к устройству.")
                    }
                }
            },
            top = 15,
        )
    }

    /** Открыть журнал подключений для просмотра и экспорта. */
    internal fun openJournal() = startActivity(Intent(this, JournalActivity::class.java))

    /** Показать настройки и справочную информацию. */
    private fun options() {
        menu(
            "Настройки",
            listOf(
                "Блокировка при обрыве" to ::openVpnSettings,
                "Плитка быстрых настроек" to ::addQuickTile,
                "Подключение и данные" to ::showDataNotice,
                "Журнал подключений" to { openJournal() },
                "О приложении" to ::about,
            ),
            icons =
                listOf(
                    R.drawable.ic_shield,
                    R.drawable.ic_home,
                    R.drawable.ic_globe,
                    R.drawable.ic_doc,
                    R.drawable.ic_info,
                ),
        )
    }

    /** Объяснить последствия системной блокировки до перехода в настройки Android. */
    private fun openVpnSettings() {
        confirm(
            "Блокировка при обрыве",
            "В настройках VPN выберите Relative Proxy. Включите постоянную работу VPN и блокировку соединений без " +
                "VPN. Блокировка может помешать импорту с ПК при отключённом VPN.",
            "Открыть настройки",
        ) {
            runCatching { startActivity(Intent(Settings.ACTION_VPN_SETTINGS)) }
                .onFailure { say("Откройте настройки VPN в Android.") }
        }
    }

    /** Запросить системный диалог добавления плитки там, где он поддерживается. */
    private fun addQuickTile() {
        if (Build.VERSION.SDK_INT >= 33) {
            getSystemService(android.app.StatusBarManager::class.java).requestAddTileService(
                android.content.ComponentName(this, Quick::class.java),
                "Relative Proxy",
                android.graphics.drawable.Icon.createWithResource(this, R.drawable.mark),
                mainExecutor,
            ) {}
        } else say("Откройте панель быстрых настроек и добавьте плитку Relative Proxy.")
    }

    /** Описать проверку выхода и хранение пользовательских данных на устройстве. */
    private fun showDataNotice() {
        info(
            "Подключение и данные",
            "Прокси передаёт TCP через CONNECT. UDP на этом маршруте заблокирован. " +
                "Прямые подключения используют IP вашей сети. Для DNS и проверок используется Cloudflare.\n\n" +
                "Если прямого выхода нет, для глобуса один раз за сеанс выполняется прямой запрос к Cloudflare. " +
                "Сервис видит внешний IP сети. Для карты используется только код страны.\n\n" +
                "Каждый выход проверяется отдельно. Задержка включает проверочный HTTPS-запрос через выбранный сервер. " +
                "Статистика не видит передачи исключённых из VPN приложений.\n\n" +
                "Профили шифруются ключом из Android Keystore. Список приложений обрабатывается на телефоне.",
        )
    }

    /** Показать сведения о приложении и дать доступ к условиям лицензии без сети. */
    private fun about() {
        val version = packageManager.getPackageInfo(packageName, 0).versionName
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle("Relative Proxy $version")
                .setMessage(
                    "Клиент прокси и VPN для Android 10 и новее. Настраивайте маршруты для приложений и сайтов или " +
                        "переносите профили с ПК по QR-коду.\n\n" +
                        "© 2026 Hippukki. Программу можно изменять и распространять по GNU GPL версии 3 или более поздней. " +
                        "Гарантии не предоставляются.\n\n" +
                        "Сетевой модуль — sing-box 1.14.10 (GPLv3+).\nСканер QR-кодов — ZXing (Apache 2.0)."
                )
                .setNeutralButton("Лицензия") { _, _ ->
                    val text =
                        listOf("NOTICE.txt", "LICENSE").joinToString("\n\n") { name ->
                            assets.open("licenses/$name").bufferedReader().use { it.readText() }
                        }
                    val catalogLicense =
                        assets.open("V2Fly-LICENSE.txt").bufferedReader().use { it.readText() }
                    info("Лицензии", text + "\n\nV2Fly Domain List Community\n" + catalogLicense)
                }
                .setPositiveButton("Понятно", null)
        )
    }

    /**
     * Показать информационный диалог.
     *
     * @param title Заголовок.
     * @param message Текст сообщения.
     */
    internal fun info(title: String, message: String) {
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle(title)
                .setMessage(message)
                .setPositiveButton("Понятно", null)
        )
    }

    /**
     * Проверить доступность изменения настроек.
     *
     * @return Истина при отключённом VPN.
     */
    internal fun editable(): Boolean {
        if (!Tunnel.state.running) return true
        say("Сначала отключите VPN.")
        return false
    }

    /** Показать параметры подключения и запросить разрешения. */
    internal fun beginConnection() {
        val profile = data.current
        if (profile == null && (!data.managed || data.single)) {
            navigate(PROFILES_PAGE)
            return
        }
        if (
            data.single &&
                data.subscriptions
                    .find { it.id == profile?.source }
                    ?.expired(System.currentTimeMillis() / 1000) == true
        ) {
            say("Подписка истекла. Обновите её или выберите другое подключение.")
            return
        }
        confirm(
            if (data.single) "Подключить «" + profile?.name + "»?" else "Подключить по правилам?",
            connectionPrompt(SessionPlan(data)),
            "Подключить",
        ) {
            if (
                Build.VERSION.SDK_INT >= 33 &&
                    checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) !=
                        PackageManager.PERMISSION_GRANTED
            )
                requestPermissions(
                    arrayOf(Manifest.permission.POST_NOTIFICATIONS),
                    REQUEST_NOTIFICATIONS,
                )
            else prepareVpn()
        }
    }

    /** Показать риски запуска для того же набора правил и профилей, который будет применён. */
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
            append(Tunnel.state.exclusionNotice())
        }
        val unresolved =
            settings.groups.sumOf { group -> group.items.count { it.kind == "windows" } }
        if (unresolved > 0)
            append(
                "\n\nНеактивных правил Windows — $unresolved. Назначьте приложения в «Маршрутах»."
            )
    }

    /** Запросить системное разрешение или запустить VPN. */
    private fun prepareVpn() {
        val permissionIntent = VpnService.prepare(this)
        if (permissionIntent == null) {
            if (!Tunnel.state.running) Tunnel.start(this)
        } else startActivityForResult(permissionIntent, REQUEST_VPN)
    }

    /** Запросить доступ к камере и открыть сканер. */
    internal fun scan() {
        if (!editable()) return
        if (checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(arrayOf(Manifest.permission.CAMERA), REQUEST_CAMERA)
        else startActivityForResult(Intent(this, Scanner::class.java), REQUEST_SCAN)
    }

    /**
     * Продолжить действие после ответа на запрос разрешения.
     *
     * @param code Код запроса.
     * @param permissions Запрошенные разрешения.
     * @param results Ответы Android.
     */
    override fun onRequestPermissionsResult(
        code: Int,
        permissions: Array<out String>,
        results: IntArray,
    ) {
        super.onRequestPermissionsResult(code, permissions, results)
        if (code == REQUEST_NOTIFICATIONS) prepareVpn()
        else if (
            code == REQUEST_CAMERA && results.firstOrNull() == PackageManager.PERMISSION_GRANTED
        )
            scan()
        else say("Камера нужна только для сканирования QR.")
    }

    /**
     * Обработать результат сканирования или разрешения VPN.
     *
     * @param request Код запроса.
     * @param result Результат действия.
     * @param intent Возвращённые данные.
     */
    override fun onActivityResult(request: Int, result: Int, intent: Intent?) {
        super.onActivityResult(request, result, intent)
        if (result != RESULT_OK) {
            if (request == REQUEST_VPN) journal.warning("PermissionDenied")
            return
        }
        if (request == REQUEST_VPN && !Tunnel.state.running) Tunnel.start(this)
        if (request == REQUEST_SCAN) intent?.getStringExtra("qr")?.let(importer::receive)
        if (request == REQUEST_CATALOG) intent?.data?.let(::importCatalog)
    }
}
