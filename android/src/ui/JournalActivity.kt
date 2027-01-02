// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.os.Bundle
import android.view.WindowManager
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import java.time.ZoneId
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** Просмотр событий и экспорт всех уровней. Если пользователь прокрутил список, он не смещается. */
class JournalActivity : ComponentActivity() {
    private val host by lazy { Sheets(lifecycleScope) }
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
                if (ok)
                    host.feedback.showSnackbar(
                        "Журнал сохранён.",
                        withDismissAction = true,
                        duration = SnackbarDuration.Short,
                    )
                else
                    host.info(
                        "Журнал не сохранён",
                        "Проверьте свободное место и выберите другой файл.",
                    )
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
        val zone = ZoneId.systemDefault()
        val levels = listOf(null, Severity.INFO, Severity.WARNING, Severity.ERROR)
        val labels = listOf("Все", "Инфо", "Внимание", "Ошибки")
        var records by remember { mutableStateOf(journal.entries()) }
        var failed by remember { mutableStateOf(journal.failed) }
        LaunchedEffect(Unit) {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                while (true) {
                    if (!list.canScrollBackward && !list.isScrollInProgress && host.current == null)
                        records = journal.entries()
                    failed = journal.failed
                    delay(1200)
                }
            }
        }
        val rows =
            if (selected == 0) records else records.filter { it.level == levels[selected] }
        val count = if (selected == 0) records.size.toString() else "${rows.size} из ${records.size}"

        /** При повороте сохранять позицию, при выборе другого фильтра показать начало списка. */
        fun chooseLevel() {
            scope.launch {
                val options = labels.mapIndexed { i, text -> i to text }
                val level = host.choose("Уровень", options, selected) ?: return@launch
                if (selected != level) {
                    selected = level
                    list.requestScrollToItem(0)
                }
            }
        }

        BoxWithConstraints(
            Modifier.fillMaxSize().background(Ink).safeDrawingPadding(),
            contentAlignment = Alignment.TopCenter,
        ) {
            val compact = maxHeight < 500.dp * LocalDensity.current.fontScale
            val noteHeight = maxHeight * .28f
            val content = Modifier.fillMaxWidth().padding(horizontal = 16.dp)
            Column(
                Modifier.widthIn(max = 650.dp)
                    .fillMaxSize()
                    .padding(vertical = if (compact) 6.dp else 16.dp),
                verticalArrangement = Arrangement.spacedBy(if (compact) 6.dp else 12.dp),
            ) {
                Row(
                    Modifier.fillMaxWidth().padding(horizontal = 4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Box(Modifier.rotate(180f)) {
                        IconAction(R.drawable.ic_arrow, "Назад") { finish() }
                    }
                    Spacer(Modifier.width(16.dp))
                    Title("Журнал подключений", Modifier.weight(1f), if (compact) 16 else 20)
                    if (compact)
                        IconAction(R.drawable.ic_doc, "Сохранить журнал", Mint, !exporting) {
                            saveJournal()
                        }
                }
                Row(
                    content,
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    Title("События", size = if (compact) 14 else 16)
                    Caption(count, Modifier.weight(1f), size = 14)
                    // В альбомной ориентации оставляем высоту для самих записей.
                    if (compact) {
                        Surface(
                            onClick = ::chooseLevel,
                            shape = Corners,
                            color = Field,
                            modifier = Modifier.semantics { contentDescription = "Уровень событий" },
                        ) {
                            Row(
                                Modifier.heightIn(min = 44.dp).padding(horizontal = 12.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                Title(labels[selected], size = 14)
                                Box(Modifier.rotate(90f)) { Symbol(R.drawable.ic_chev, Hint, 17) }
                            }
                        }
                    }
                }
                if (!compact) Box(content) {
                    Picker("Уровень событий", labels[selected], action = ::chooseLevel)
                }
                LazyColumn(
                    content.weight(1f).clip(Corners).background(Panel),
                    state = list,
                ) {
                    if (rows.isEmpty())
                        item { Caption("Нет событий этого уровня", Modifier.padding(14.dp)) }
                    items(rows) { record ->
                        Column(
                            Modifier.fillMaxWidth()
                                .clickable {
                                    scope.launch {
                                        host.show(record.title(), "Закрыть", secure = true) {
                                            EventDetails(record, zone)
                                        }
                                    }
                                }
                                .padding(14.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            FlowRow(
                                Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Caption(record.level.label, tone = record.level.accent, size = 12)
                                Caption(remember(record, zone) { record.localTime(zone) }, size = 12)
                            }
                            Title(record.title(), size = 15)
                            val summary = remember(record) { record.summary() }
                            if (summary.isNotBlank()) Caption(summary, lines = 2)
                        }
                        DividerLine()
                    }
                }
                Column(
                    content.heightIn(max = noteHeight).verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(5.dp),
                ) {
                    if (failed)
                        Caption(
                            "Не все события записаны. Проверьте свободное место.",
                            tone = Rose,
                        )
                    Caption(
                        "Время на устройстве · ${zone.id}. " +
                            "В файл попадут все уровни, время UTC, домены и IP.",
                        size = 12,
                    )
                }
                if (!compact)
                    Action(
                        "Сохранить журнал",
                        content,
                        R.drawable.ic_doc,
                        primary = true,
                        enabled = !exporting,
                        action = ::saveJournal,
                    )
            }
            if (host.current == null)
                Feedback(
                    host,
                    Modifier.align(Alignment.BottomCenter)
                        .padding(bottom = if (compact) 6.dp else 78.dp),
                )
        }
        SheetHost(host)
    }

    /** Открыть один и тот же системный выбор файла из обеих компоновок журнала. */
    private fun saveJournal() {
        runCatching { destination.launch("RelativeProxy-Android.txt") }
            .onFailure {
                lifecycleScope.launch {
                    host.info(
                        "Не удалось выбрать файл",
                        "Проверьте доступ к файловому менеджеру Android и повторите.",
                    )
                }
            }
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
        "TrafficReadFailed" -> "Ошибка чтения счётчиков"
        "ControlFailed" -> "Нет связи с сетевым модулем"
        "Cancelled" -> "Запрос отменён"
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
        "HttpStatus" -> listOfNotNull("Ответ прокси", field("code")).joinToString(" · ")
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

/** Технические строки раскрываются по запросу и доступны для выделения. */
@Composable
private fun EventDetails(row: LogRow, zone: ZoneId) {
    var expanded by remember(row) { mutableStateOf(false) }
    val facts = remember(row) { row.properties() }
    val summary = remember(row) { row.summary() }
    if (summary.isNotEmpty() &&
        (facts.isEmpty() || row.localDetail != null || row.event == "Traffic"))
        Caption(summary, tone = Fore, size = 14)
    CardGroup(background = Field) {
        Property("Время", row.localTime(zone, precise = true))
        DividerLine()
        Property("Уровень", row.level.label, row.level.accent)
        for ((key, value) in facts) {
            DividerLine()
            Property(key, value)
        }
    }
    Action(
        if (expanded) "Скрыть подробности" else "Технические подробности",
        Modifier.fillMaxWidth(),
        icon = R.drawable.ic_doc,
        flat = true,
    ) { expanded = !expanded }
    if (expanded) {
        SelectionContainer {
            Text(
                row.line.replace(" event=", "\nevent=").replace(" session=", "\nsession="),
                fontFamily = FontFamily.Monospace,
                fontSize = 13.sp,
                lineHeight = 19.sp,
            )
        }
    }
}
