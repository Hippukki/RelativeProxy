// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.os.Bundle
import android.view.WindowManager
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** Просмотр событий и экспорт всех уровней. Если пользователь прокрутил список, он не смещается. */
class JournalActivity : ComponentActivity() {
    private var exporting by mutableStateOf(false)
    private val destination =
        registerForActivityResult(ActivityResultContracts.CreateDocument("text/plain")) { uri ->
            if (uri?.scheme != "content") return@registerForActivityResult
            exporting = true
            lifecycleScope.launch {
                val ok =
                    withContext(Dispatchers.IO) {
                        runCatching {
                            checkNotNull(contentResolver.openOutputStream(uri)).use {
                                journal.export(it)
                            }
                        }
                            .isSuccess
                    }
                exporting = false
                Toast.makeText(
                        this@JournalActivity,
                        if (ok) "Журнал сохранён." else "Ошибка сохранения. Выберите другой файл.",
                        Toast.LENGTH_LONG,
                    )
                    .show()
            }
        }

    /** Защитить окно журнала от захвата экрана и показать список событий. */
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        setContent { RelativeTheme { Journal() } }
    }

    /** Обновлять записи только у начала видимого списка, не сбивая чтение истории. */
    @Composable
    private fun Journal() {
        var selected by rememberSaveable { mutableIntStateOf(0) }
        val list = rememberLazyListState()
        val scope = rememberCoroutineScope()
        val host = remember { Sheets(scope) }
        val levels = listOf(null, Severity.INFO, Severity.WARNING, Severity.ERROR)
        val labels = listOf("Все", "Инфо", "Внимание", "Ошибки")
        var records by remember { mutableStateOf(journal.entries()) }
        var failed by remember { mutableStateOf(journal.failed) }
        LaunchedEffect(selected) {
            list.scrollToItem(0)
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                while (true) {
                    if (list.firstVisibleItemIndex == 0 && host.current == null)
                        records = journal.entries()
                    failed = journal.failed
                    delay(1200)
                }
            }
        }
        val counters = labels.mapIndexed { i, label ->
            label + " · " + if (i == 0) records.size else records.count { it.level == levels[i] }
        }
        Box(
            Modifier.fillMaxSize().background(Ink).safeDrawingPadding(),
            contentAlignment = Alignment.TopCenter,
        ) {
            Column(
                Modifier.widthIn(max = 650.dp).fillMaxHeight().padding(16.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Box(Modifier.rotate(180f)) {
                        IconAction(R.drawable.ic_chev, "Назад") { finish() }
                    }
                    Title("Журнал подключений", Modifier.weight(1f), 20)
                }
                Picker("Уровень событий", counters[selected]) {
                    scope.launch {
                        host
                            .choose(
                                "Уровень",
                                counters.mapIndexed { i, text -> i to text },
                                selected,
                            )
                            ?.let { selected = it }
                    }
                }
                val rows =
                    if (selected == 0) records else records.filter { it.level == levels[selected] }
                if (rows.isEmpty()) Caption("Нет событий этого уровня")
                LazyColumn(Modifier.weight(1f).clip(Corners).background(Panel), state = list) {
                    items(rows) { record ->
                        Column(
                            Modifier.fillMaxWidth()
                                .clickable {
                                    scope.launch {
                                        host.show(record.title(), "Закрыть", secure = true) {
                                            SelectionContainer {
                                                Text(
                                                    record.utc +
                                                        "\n" +
                                                        record.level +
                                                        "\n" +
                                                        record.event +
                                                        "\n" +
                                                        record.fields.replace(" ", "\n") +
                                                        "\nsession=" +
                                                        record.session,
                                                    fontFamily = FontFamily.Monospace,
                                                    fontSize = 13.sp,
                                                )
                                            }
                                        }
                                    }
                                }
                                .padding(14.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            Row(
                                Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Caption(record.level.name, tone = record.level.accent, size = 12)
                                Caption(record.utc, size = 12)
                            }
                            Title(record.title(), size = 15)
                            Caption(record.detail(), lines = 2)
                        }
                        DividerLine()
                    }
                }
                Caption(
                    if (failed) "Не все события записаны. Проверьте свободное место."
                    else "Время UTC. Файл содержит домены и IP. Экспорт включает все уровни.",
                    tone = if (failed) Rose else Soft,
                )
                Action(
                    "Сохранить журнал",
                    Modifier.fillMaxWidth(),
                    R.drawable.ic_doc,
                    primary = true,
                    enabled = !exporting,
                ) {
                    runCatching { destination.launch("RelativeProxy-Android.txt") }
                        .onFailure {
                            Toast.makeText(
                                    this@JournalActivity,
                                    "Не удалось открыть выбор файла.",
                                    Toast.LENGTH_SHORT,
                                )
                                .show()
                        }
                }
            }
        }
        SheetHost(host)
    }
}

/** Цвет выделения уровня события. */
internal val Severity.accent
    get() =
        when (this) {
            Severity.INFO -> Mint
            Severity.WARNING -> Amber
            Severity.ERROR -> Rose
        }

/**
 * Подобрать заголовок события.
 *
 * @return Русская подпись или исходный код неизвестного события.
 */
internal fun LogRow.title() =
    when (event) {
        "AppStart" -> "Клиент запущен"
        "Connecting" -> "Подключение"
        "GroupStopped" -> "Трафик группы остановлен"
        "TrafficWarning" -> "Достигнут порог расхода"
        "TrafficStopped" -> "Профиль остановлен по лимиту"
        "TrafficWriteFailed" -> "Статистика недоступна"
        "GroupChanged" -> "Выход группы изменён"
        "SubscriptionFailed" -> "Проверьте подписку"
        "SubscriptionUpdated" -> "Список серверов обновлён"
        "VpnStart" -> "Настройки VPN"
        "VpnStartFailed" -> "Ошибка подключения"
        "ConfigChecked" -> "Конфигурация проверена"
        "TunnelReady" -> "Туннель запущен"
        "NetworkChanged" -> "Смена сети"
        "NetworkLost" -> "Нет сети"
        "NetworkUpdateFailed" -> "Ошибка смены сети"
        "PermissionDenied",
        "PermissionRevoked" -> "Нет разрешения на VPN"
        "ProbeOk" -> "Проверка связи пройдена"
        "ProbeFailed" -> "Связь не подтверждена"
        "Traffic" -> "Статистика соединений"
        "Stopped" -> "Отключено"
        "HttpStatus" -> "Ответ прокси  ·  " + field("code")
        "Timeout" -> "Время ожидания истекло"
        "Reset",
        "Aborted" -> "Соединение прервано"
        "BrokenPipe",
        "Closed" -> "Соединение закрыто"
        "Unreachable" -> "Адрес недоступен"
        "Refused" -> "Соединение отклонено"
        "Certificate" -> "Ошибка сертификата"
        "DnsFailure" -> "Ошибка DNS"
        "TlsHandshake" -> "Ошибка согласования TLS"
        "MissingDnsMapping" -> "Адрес устарел"
        "EngineMessage",
        "Failed" -> "Событие сетевого модуля"
        "RouteRejected" -> "Блокировка по правилу"
        "MeterDisconnected",
        "MeterStartFailed" -> "Счётчики недоступны"
        "VaultWriteFailed",
        "VaultReadFailed" -> "Ошибка хранилища"
        "ImportComplete" -> "Импорт завершён"
        "ImportFailed",
        "ImportRejected" -> "Ошибка импорта"
        "LatencyUnavailable" -> "Пинг недоступен"
        "LogOverflow",
        "LogReadFailed" -> "Журнал неполный"
        else -> event
    }

/**
 * Составить пояснение к строке журнала.
 *
 * @return Данные соединения, показатели проверки или идентификатор сеанса.
 */
private fun LogRow.detail(): String {
    localDetail?.let {
        return it
    }
    val endpoint = field("domain") ?: field("target")
    val route =
        when (field("route")) {
            "proxy" -> "Прокси"
            "vpn" -> "VPN"
            "direct" -> "Напрямую"
            else -> null
        }
    return when (event) {
        "AppStart" -> "Версия " + field("version") + "  ·  Android API " + field("api")
        "VpnStart" -> "Сайтов " + field("domains") + "  ·  Приложений " + field("apps")
        "Traffic" ->
            field("vpnAttempts")?.let { "VPN " + it + "  ·  " }.orEmpty() +
                "Прокси " +
                field("proxyAttempts") +
                "  ·  Напрямую " +
                field("directAttempts") +
                "  ·  Со сбоями " +
                field("affectedFlows")
        "NetworkChanged" -> field("type").orEmpty()
        "ProbeOk",
        "ProbeFailed" ->
            field("ms") +
                " мс  ·  Успешно " +
                field("probesOk") +
                "  ·  Сбоев " +
                field("probesFailed")
        else ->
            listOfNotNull(
                    endpoint,
                    route,
                    field("network")?.uppercase(),
                    field("query"),
                    field("age"),
                    field("cause"),
                )
                .joinToString("  ·  ")
                .ifEmpty { "Сеанс  ·  $session" }
    }
}
