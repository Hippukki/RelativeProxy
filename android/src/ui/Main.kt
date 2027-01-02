// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.Manifest
import android.app.Activity
import android.content.ComponentName
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.net.VpnService
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import androidx.compose.material3.SnackbarDuration
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** Владелец системных диалогов Android. Профили и реквизиты остаются внутри процесса. */
class Main : ComponentActivity() {
    internal val client: Client by viewModels()

    private val vpnPermission =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
            if (it.resultCode == Activity.RESULT_OK) startApproved()
            else {
                client.pendingStart = null
                journal.warning("PermissionDenied")
            }
        }
    private val notifications =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) { prepareVpn() }
    private val reader =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
            if (it.resultCode == Activity.RESULT_OK)
                it.data?.getStringExtra("qr")?.let { ticket ->
                    client.launch { client.receive(ticket) }
                }
        }
    private val camera =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) {
            if (it) reader.launch(Intent(this, Scanner::class.java))
            else client.say("Камера нужна только для сканирования QR.")
        }
    private val catalog =
        registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
            if (uri != null) client.launch { client.importCatalog(uri) }
        }

    /** Подключить Compose и обрабатывать системные запросы только в активном окне. */
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
        )
        setContent { RelativeTheme { ClientScreen(client) } }
        if (savedInstanceState == null) handle(intent)
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.RESUMED) {
                launch { client.foreground() }
                launch {
                    for (message in client.notices)
                        client.sheets.feedback.showSnackbar(
                            message,
                            withDismissAction = true,
                            duration = if (message.length > 65) SnackbarDuration.Long else SnackbarDuration.Short,
                        )
                }
                launch {
                    for (request in client.requests) {
                        runCatching { perform(request) }
                            .onFailure {
                                if (request == DeviceAction.Vpn) client.pendingStart = null
                                client.say("Действие недоступно на этом устройстве.")
                            }
                    }
                }
            }
        }
    }

    /** Принять действие из уведомления или плитки в уже открытом окне. */
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handle(intent)
    }

    /** Открыть статистику или запросить подтверждение отключения. */
    private fun handle(intent: Intent) {
        if (intent.getBooleanExtra("showTraffic", false)) client.go(Section.Traffic)
        if (intent.action == Tunnel.REVIEW_STOP) client.disconnect()
    }

    /** Выполнить системное действие с проверкой возможностей версии Android. */
    private fun perform(action: DeviceAction) {
        when (action) {
            DeviceAction.Vpn -> {
                if (
                    Build.VERSION.SDK_INT >= 33 &&
                        checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) !=
                            PackageManager.PERMISSION_GRANTED
                )
                    notifications.launch(Manifest.permission.POST_NOTIFICATIONS)
                else prepareVpn()
            }
            DeviceAction.Scan ->
                if (Tunnel.state.running) client.say("Сначала отключите VPN.")
                else camera.launch(Manifest.permission.CAMERA)
            DeviceAction.OpenCatalog ->
                catalog.launch(
                    arrayOf("application/json", "text/plain", "application/octet-stream")
                )
            DeviceAction.VpnSettings -> startActivity(Intent(Settings.ACTION_VPN_SETTINGS))
            DeviceAction.Journal -> startActivity(Intent(this, JournalActivity::class.java))
            DeviceAction.AddTile -> {
                if (Build.VERSION.SDK_INT >= 33) {
                    getSystemService(android.app.StatusBarManager::class.java)
                        .requestAddTileService(
                            ComponentName(this, Quick::class.java),
                            "Relative Proxy",
                            android.graphics.drawable.Icon.createWithResource(
                                this,
                                R.drawable.mark,
                            ),
                            mainExecutor,
                        ) { result ->
                            if (
                                result ==
                                    android.app.StatusBarManager
                                        .TILE_ADD_REQUEST_RESULT_TILE_ADDED ||
                                    result ==
                                        android.app.StatusBarManager
                                            .TILE_ADD_REQUEST_RESULT_TILE_ALREADY_ADDED
                            )
                                client.say("Плитка доступна в быстрых настройках")
                        }
                } else
                    client.say("Откройте панель быстрых настроек и добавьте плитку Relative Proxy.")
            }
        }
    }

    /** Запросить разрешение Android, если VPN ещё не одобрен. */
    private fun prepareVpn() {
        val permission = VpnService.prepare(this)
        if (permission == null) startApproved() else vpnPermission.launch(permission)
    }

    /** Старое разрешение после поворота, смены настроек или отмены не запускает другой профиль. */
    private fun startApproved() {
        val expected = client.pendingStart ?: return
        client.pendingStart = null
        if (!Tunnel.state.running && expected == client.data.revision && !client.sheets.writing)
            Tunnel.start(this, expected)
        else client.say("Сеанс изменился. Проверьте подключения.")
    }
}

/** Собрать управление системой, журнал, перенос и каталог в одной панели. */
internal suspend fun Client.settings() {
    sheets.show("Настройки и действия") {
        CardGroup(background = Field) {
            Entry("Плитка быстрых настроек", "Добавить в панель Android", R.drawable.ic_home, Sky) {
                system(DeviceAction.AddTile)
            }
            DividerLine()
            Entry(
                "Приложения вне VPN",
                "Исключено приложений · " + data.excludedApps.size,
                R.drawable.ic_box,
                Amber,
                enabled = !unavailable,
            ) {
                launch { editExclusions() }
            }
            DividerLine()
            Entry("Блокировка при обрыве", "Системные настройки VPN", R.drawable.ic_shield) {
                launch {
                    if (
                        sheets.confirm(
                            "Блокировка при обрыве",
                            "В настройках VPN выберите Relative Proxy. " +
                                "Включите постоянную работу VPN и блокировку соединений без VPN. Блокировка может " +
                                "помешать импорту с ПК при отключённом VPN.",
                            "Открыть настройки",
                        )
                    )
                        system(DeviceAction.VpnSettings)
                }
            }
            DividerLine()
            Entry(
                "Сканировать QR",
                "Подключения и правила с ПК",
                R.drawable.ic_qr,
                Sky,
                enabled = !unavailable,
            ) {
                if (!status.running) sheets.dismiss()
                system(DeviceAction.Scan)
            }
        }
        CardGroup(background = Field) {
            Entry("Журнал подключений", "События и экспорт", R.drawable.ic_doc) {
                system(DeviceAction.Journal)
            }
            DividerLine()
            Entry(
                "Каталог сервисов",
                "Обновления V2Fly",
                R.drawable.ic_layers,
                enabled = !unavailable,
            ) {
                launch { showCatalog() }
            }
            DividerLine()
            Entry("Подключение и данные", "Сеть и конфиденциальность", R.drawable.ic_globe, Sky) {
                launch { privacy() }
            }
            DividerLine()
            Entry("О приложении", "Версия и лицензия", R.drawable.ic_info, Sky) {
                launch { about() }
            }
        }
    }
}

/** Объяснить сетевые запросы и границы учёта трафика до подключения. */
private suspend fun Client.privacy() {
    sheets.show("Подключение и данные", "Понятно") {
        Heading("Как идёт трафик")
        Caption("Прокси передаёт TCP через CONNECT и блокирует UDP. При прямом подключении сайт видит IP вашей сети.")
        Heading("Проверка выходов")
        Caption("Для DNS и проверок используется Cloudflare. Задержка каждого выхода включает проверочный HTTPS-запрос через выбранный сервер.")
        Notice("Если прямого выхода нет, один раз за сеанс глобус запрашивает страну напрямую у Cloudflare. Сервис видит внешний IP сети. Для карты используется только код страны.")
        Heading("Что хранится на телефоне")
        Caption("Профили зашифрованы ключом из Android Keystore. Список приложений обрабатывается на устройстве.")
        Caption("Трафик приложений вне системного VPN в статистику не попадает.")
    }
}

/** Показать сведения о приложении и дать доступ к условиям лицензии без сети. */
private suspend fun Client.about() {
    val version = context.packageManager.getPackageInfo(context.packageName, 0).versionName
    sheets.show("Relative Proxy $version") {
        Caption(
            "Прокси и VPN для Android 10 и новее. Настраивайте маршруты для приложений и сайтов или переносите профили с ПК по QR-коду."
        )
        Caption(
            "© 2026 Hippukki · GPL-3.0-or-later. Программа предоставляется без гарантии.\n\nsing-box 1.14.10 · ZXing · Kotlin · Jetpack Compose · Inter · Lucide"
        )
        Action("Лицензии", icon = R.drawable.ic_doc) {
            launch {
                val text =
                    withContext(Dispatchers.IO) {
                        listOf(
                                "licenses/NOTICE.txt",
                                "licenses/LICENSE",
                                "licenses/Inter.txt",
                                "licenses/Lucide.txt",
                                "V2Fly-LICENSE.txt",
                                "licenses/zxing-LICENSE",
                                "licenses/kotlin-LICENSE",
                                "licenses/sing-box-COPYING",
                            )
                            .joinToString("\n\n") { path ->
                                context.assets.open(path).bufferedReader().use { it.readText() }
                            }
                    }
                sheets.info("Лицензии", text)
            }
        }
    }
}
