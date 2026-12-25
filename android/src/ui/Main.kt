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
    internal var trafficRange = 0

    /** Выбранное направление для детализации. */
    internal var trafficDirection = "proxy"

    /** Выбранный профиль либо отсутствие дополнительного фильтра. */
    internal var trafficProfile: String? = null

    /** Признак выполняющегося запроса поставщику. */
    internal var refreshing = false

    /** Следующая проверка расписания в секундах Unix. */
    private var nextRefresh = 0L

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
                if (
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
                if (last != status) {
                    last = status
                    render()
                }
                val meter = Tunnel.meter
                if (meter != null)
                    counter?.text =
                        "↓  " + formatTraffic(meter.down) + "      ↑  " + formatTraffic(meter.up)
                mainHandler.postDelayed(this, 800)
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
        if (intent.getBooleanExtra("showTraffic", false)) page = TRAFFIC_PAGE
        try {
            data = Vault.load(this)
        } catch (e: Exception) {
            journal.error("VaultReadFailed", e)
            vaultUnavailable = true
        }
        render()
    }

    /** Открыть расход из уведомления в уже запущенном приложении. */
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        if (intent.getBooleanExtra("showTraffic", false)) navigate(TRAFFIC_PAGE)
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

    /** Вернуться на главный экран или выйти из окна. */
    override fun onBackPressed() {
        if (page != HOME_PAGE) navigate(HOME_PAGE) else super.onBackPressed()
    }

    /**
     * Переключить раздел и обновить содержимое.
     *
     * @param destination Индекс целевого раздела.
     */
    internal fun navigate(destination: Int) {
        page = destination
        render()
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
     * Сохранить настройки при отключённом VPN и обновить экран.
     *
     * @param value Предлагаемые данные.
     * @return Истина после успешной записи.
     */
    internal fun save(value: ClientSettings, deferred: Boolean = false): Boolean {
        if (Tunnel.state.running && !deferred || vaultUnavailable) {
            say("Для изменения настроек отключите VPN.")
            return false
        }
        try {
            data = Vault.save(this, value)
        } catch (e: Exception) {
            journal.error("VaultWriteFailed", e)
            say("Не удалось сохранить данные в защищённом хранилище.")
            return false
        }
        render()
        return true
    }

    /** Построить текущий экран с учётом доступности хранилища. */
    private fun render() {
        val root = FrameLayout(this)
        insets(root)
        val scroll = ScrollView(this).apply { isVerticalScrollBarEnabled = false }
        root.addView(
            scroll,
            FrameLayout.LayoutParams(
                minOf(resources.displayMetrics.widthPixels, dp(600)),
                Full,
                Gravity.CENTER_HORIZONTAL,
            ),
        )
        val body = column()
        body.setPadding(dp(19), dp(14), dp(19), dp(32))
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
                else -> counter = renderHome(body)
            }
        setContentView(root)
    }

    /**
     * Добавить заголовок и кнопку навигации.
     *
     * @param body Контейнер экрана.
     */
    private fun renderHeader(body: LinearLayout) {
        val header = body.add(row())
        if (page == HOME_PAGE) {
            header.add(ImageView(this).apply { setImageResource(R.drawable.mark) }, dp(32), dp(32))
            header.add(label("Relative Proxy", 21, Text, true), 0, left = 10, weight = 1f)
            header.add(
                button("•••", false, Mint) { options() }
                    .apply { contentDescription = "Настройки и справка" },
                dp(48),
            )
        } else {
            header.add(
                button("‹") { navigate(HOME_PAGE) }.apply { contentDescription = "Назад" },
                dp(48),
            )
            header.add(
                label(
                    when (page) {
                        PROFILES_PAGE -> "Подключения"
                        TRAFFIC_PAGE -> "Трафик"
                        else -> "Маршруты"
                    },
                    23,
                    Text,
                    true,
                ),
                0,
                left = 14,
                weight = 1f,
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
            "Не удалось расшифровать профили. После сброса можно добавить их вручную или перенести с компьютера."
        )
        body.add(
            button("Сбросить данные", false, Rose) {
                confirm(
                    "Сбросить хранилище?",
                    "Все локальные профили и правила будут удалены.",
                    "Сбросить",
                ) {
                    Vault.reset(this)
                    data = ClientSettings()
                    vaultUnavailable = false
                    navigate(HOME_PAGE)
                }
            },
            top = 15,
        )
    }

    /** Открыть журнал подключений для просмотра и экспорта. */
    internal fun openJournal() = startActivity(Intent(this, JournalActivity::class.java))

    /** Показать настройки и справочную информацию. */
    private fun options() {
        val items =
            arrayOf(
                "Блокировка при обрыве",
                "Плитка быстрых настроек",
                "Подключение и данные",
                "Журнал подключений",
                "О приложении",
            )
        secureDialog(
            AlertDialog.Builder(this).setTitle("Настройки").setItems(items) { _, index ->
                when (index) {
                    0 ->
                        confirm(
                            "Блокировка при обрыве",
                            "В настройках VPN выберите Relative Proxy. Включите постоянную работу VPN и блокировку соединений без VPN. Блокировка может помешать импорту с ПК при отключённом VPN.",
                            "Открыть настройки",
                        ) {
                            runCatching { startActivity(Intent(Settings.ACTION_VPN_SETTINGS)) }
                                .onFailure { say("Откройте настройки VPN в Android.") }
                        }
                    1 ->
                        if (Build.VERSION.SDK_INT >= 33) {
                            getSystemService(android.app.StatusBarManager::class.java)
                                .requestAddTileService(
                                    android.content.ComponentName(this, Quick::class.java),
                                    "Relative Proxy",
                                    android.graphics.drawable.Icon.createWithResource(
                                        this,
                                        R.drawable.mark,
                                    ),
                                    mainExecutor,
                                ) {}
                        } else
                            say(
                                "Откройте панель быстрых настроек и добавьте плитку Relative Proxy."
                            )
                    2 ->
                        info(
                            "Подключение и данные",
                            "Прокси передаёт TCP через CONNECT. UDP на этом маршруте заблокирован. Прямые подключения используют IP вашей сети. Системные DNS-запросы идут через прокси к Cloudflare по HTTPS.\n\nРаз в минуту приложение проверяет IP и страну выхода через 1.1.1.1. Пинг показывает время TCP-подключения к прокси. Счётчики учитывают весь туннель.\n\nПрофили шифруются ключом из Android Keystore. Список приложений обрабатывается на телефоне.",
                        )
                    3 -> openJournal()
                    else -> about()
                }
            }
        )
    }

    /** Показать сведения о приложении и дать доступ к условиям лицензии без сети. */
    private fun about() {
        val version = packageManager.getPackageInfo(packageName, 0).versionName
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle("Relative Proxy $version")
                .setMessage(
                    "Клиент HTTP- и HTTPS-прокси для Android 10 и новее. Настраивайте маршруты для приложений и сайтов или переносите профили с ПК по QR-коду.\n\n" +
                        "© 2026 Hippukki. Программу можно изменять и распространять по GNU GPL версии 3 или более поздней. Гарантии не предоставляются.\n\n" +
                        "Сетевой модуль — sing-box 1.14.10 (GPLv3+).\nСканер QR-кодов — ZXing (Apache 2.0)."
                )
                .setNeutralButton("Лицензия") { _, _ ->
                    val text =
                        listOf("NOTICE.txt", "LICENSE").joinToString("\n\n") { name ->
                            assets.open("licenses/$name").bufferedReader().use { it.readText() }
                        }
                    info("Лицензия Relative Proxy", text)
                }
                .setPositiveButton("Понятно", null)
        )
    }

    /**
     * Показать информационный диалог.
     *
     * @param title Заголовок.
     * @param s Текст сообщения.
     */
    internal fun info(title: String, s: String) {
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle(title)
                .setMessage(s)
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
        if (profile == null && !data.managed) return
        val unresolved = data.groups.sumOf { g -> g.items.count { it.kind == "windows" } }
        if (
            data.single &&
                data.subscriptions
                    .find { it.id == profile?.source }
                    ?.expired(System.currentTimeMillis() / 1000) == true
        ) {
            say("Подписка истекла. Обновите её или выберите другое подключение.")
            return
        }
        val text =
            "Android создаст локальный VPN. Используется " +
                (if (data.single) profile?.server?.description ?: "выбранный профиль"
                else "маршрутизация по правилам") +
                ". Для проверки выходов и DNS применяется Cloudflare. HTTP-прокси передают только TCP." +
                (if (SessionPlan(data).servers.values.any { it.scheme == "http" })
                    "\n\nHTTP передаёт логин и пароль прокси без шифрования."
                else "") +
                (if (unresolved > 0)
                    "\n\nНеактивных правил Windows — " +
                        unresolved +
                        ". Назначьте приложения в «Маршрутах»."
                else "")
        confirm(
            if (data.single) "Подключить «" + profile?.name + "»?" else "Подключить по правилам?",
            text,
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

    /** Запросить системное разрешение или запустить VPN. */
    private fun prepareVpn() {
        val permissionIntent = VpnService.prepare(this)
        if (permissionIntent == null) {
            if (!Tunnel.state.running) Tunnel.toggle(this)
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
        if (request == REQUEST_VPN && !Tunnel.state.running) Tunnel.toggle(this)
        if (request == REQUEST_SCAN) intent?.getStringExtra("qr")?.let(importer::receive)
        if (request == REQUEST_CATALOG) intent?.data?.let(::importCatalog)
    }
}
