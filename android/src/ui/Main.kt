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

internal const val HOME_PAGE = 0
internal const val PROFILES_PAGE = 1
internal const val ROUTES_PAGE = 2

private const val REQUEST_VPN = 1
private const val REQUEST_CAMERA = 2
private const val REQUEST_SCAN = 3
private const val REQUEST_NOTIFICATIONS = 4

class Main : Activity() {
    internal var data = BundleV1()
        private set

    internal val plan
        get() = data.rules ?: Rules()

    private var page = HOME_PAGE
    private var vaultUnavailable = false
    private var last = Status()
    private var counter: TextView? = null
    private val importer = ImportCoordinator(this)
    private val mainHandler = Handler(Looper.getMainLooper())
    internal val installed by lazy {
        packageManager
            .queryIntentActivities(
                Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER),
                0,
            )
            .filter { it.activityInfo.packageName != packageName }
            .associate { it.activityInfo.packageName to it.loadLabel(packageManager).toString() }
    }
    private val tick =
        object : Runnable {
            override fun run() {
                val status = Tunnel.state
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

    private fun formatTraffic(bytes: Long): String {
        val scale = if (bytes >= 1048576) 1048576 else 1024
        return String.format(
            Locale("ru"),
            "%.1f %s",
            bytes.toDouble() / scale,
            if (scale == 1024) "КБ" else "МБ",
        )
    }

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        page = state?.getInt("page") ?: HOME_PAGE
        try {
            data = Vault.load(this)
        } catch (e: Exception) {
            journal.error("VaultReadFailed", e)
            vaultUnavailable = true
        }
        render()
    }

    override fun onSaveInstanceState(out: Bundle) {
        out.putInt("page", page)
        super.onSaveInstanceState(out)
    }

    override fun onResume() {
        super.onResume()
        mainHandler.post(tick)
    }

    override fun onPause() {
        mainHandler.removeCallbacks(tick)
        super.onPause()
    }

    override fun onDestroy() {
        importer.cancel()
        super.onDestroy()
    }

    override fun onBackPressed() {
        if (page != HOME_PAGE) navigate(HOME_PAGE) else super.onBackPressed()
    }

    internal fun navigate(destination: Int) {
        page = destination
        render()
    }

    internal fun say(text: String) = Toast.makeText(this, text, Toast.LENGTH_LONG).show()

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

    internal fun save(value: BundleV1): Boolean {
        if (Tunnel.state.running || vaultUnavailable) {
            say("Для изменения настроек отключите VPN.")
            return false
        }
        try {
            Vault.save(this, value)
        } catch (e: Exception) {
            journal.error("VaultWriteFailed", e)
            say("Не удалось сохранить данные в защищённом хранилище.")
            return false
        }
        data = value
        render()
        return true
    }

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
                label(if (page == PROFILES_PAGE) "Профили" else "Маршруты", 23, Text, true),
                0,
                left = 14,
                weight = 1f,
            )
        }
        counter = null
        if (vaultUnavailable) {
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
                        vaultUnavailable = false
                        navigate(HOME_PAGE)
                    }
                },
                top = 15,
            )
        } else
            when (page) {
                PROFILES_PAGE -> renderProfiles(body)
                ROUTES_PAGE -> renderRoutes(body)
                else -> counter = renderHome(body)
            }
        setContentView(root)
    }

    internal fun openJournal() = startActivity(Intent(this, JournalActivity::class.java))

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
                    else ->
                        info(
                            "Relative Proxy " +
                                packageManager.getPackageInfo(packageName, 0).versionName,
                            "Клиент HTTP- и HTTPS-прокси для Android 10 и новее. Настраивайте маршруты для приложений и сайтов или переносите профили с ПК по QR-коду.\n\nСетевой модуль — sing-box 1.14.10 (GPLv3+).\nСканер QR-кодов — ZXing (Apache 2.0).\n\nЛицензии доступны в архиве исходного кода.",
                        )
                }
            }
        )
    }

    internal fun info(title: String, s: String) {
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle(title)
                .setMessage(s)
                .setPositiveButton("Понятно", null)
        )
    }

    internal fun editable(): Boolean {
        if (!Tunnel.state.running) return true
        say("Сначала отключите VPN.")
        return false
    }

    internal fun beginConnection() {
        val profile = data.profiles.getOrNull(data.active) ?: return
        val unresolved = plan.items.count { it.kind == "windows" }
        val text =
            "Android создаст локальный VPN. TCP-соединения пойдут по заданным маршрутам. На маршруте через прокси UDP заблокирован. Для проверки IP и системного DNS приложение обращается к Cloudflare через прокси." +
                (if (profile.scheme == "http")
                    "\n\nHTTP передаёт логин и пароль прокси без шифрования."
                else "") +
                (if (unresolved > 0)
                    "\n\nНеактивных правил Windows — " +
                        unresolved +
                        ". Назначьте приложения в «Маршрутах»."
                else "")
        confirm("Подключить «" + profile.name + "»?", text, "Подключить") {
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

    private fun prepareVpn() {
        val permissionIntent = VpnService.prepare(this)
        if (permissionIntent == null) {
            if (!Tunnel.state.running) Tunnel.toggle(this)
        } else startActivityForResult(permissionIntent, REQUEST_VPN)
    }

    internal fun scan() {
        if (!editable()) return
        if (checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(arrayOf(Manifest.permission.CAMERA), REQUEST_CAMERA)
        else startActivityForResult(Intent(this, Scanner::class.java), REQUEST_SCAN)
    }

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

    override fun onActivityResult(request: Int, result: Int, intent: Intent?) {
        super.onActivityResult(request, result, intent)
        if (result != RESULT_OK) {
            if (request == REQUEST_VPN) journal.warning("PermissionDenied")
            return
        }
        if (request == REQUEST_VPN && !Tunnel.state.running) Tunnel.toggle(this)
        if (request == REQUEST_SCAN) intent?.getStringExtra("qr")?.let(importer::receive)
    }
}
