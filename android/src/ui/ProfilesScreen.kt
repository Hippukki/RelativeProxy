// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import java.text.DateFormat
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Date
import kotlin.coroutines.resume
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext

/** Подготовить только видимые подписи для поиска. Адрес сервера и данные входа сюда не входят. */
internal fun ClientSettings.searchLabels(): Map<String, String> {
    val sources = subscriptions.associate { it.id to it.name }
    return connections.associate { item ->
        val text =
            listOfNotNull(
                    item.name,
                    item.country,
                    countryName(item.country),
                    sources[item.source] ?: "Свой профиль",
                    item.server.description,
                    if (item.server.isProxy) "Прокси" else "VPN",
                )
                .joinToString("\n")
                .lowercase()
        item.id to text
    }
}

/** Искать по заранее подготовленным подписям, сохраняя порядок и ограничения исходного списка. */
@Composable
internal fun matchingServers(
    data: ClientSettings,
    candidates: List<ConnectionRecord>,
    query: String,
    favorites: Boolean = false,
): List<ConnectionRecord>? {
    val labels by
        key(data.revision) {
            produceState<Map<String, String>?>(null) {
                value = withContext(Dispatchers.Default) { data.searchLabels() }
            }
        }
    val term = query.trim().lowercase()
    val index = if (term.isEmpty()) null else labels ?: return null
    return remember(candidates, index, term, favorites) {
        if (index == null && !favorites) candidates
        else
            candidates.filter {
                (!favorites || it.favorite) && (index == null || term in index.getValue(it.id))
            }
    }
}

/**
 * Выбранный порядок зависит от снимка замеров на момент команды. В пределах источника при
 * одинаковой задержке сначала идёт избранное, затем исходная последовательность поставщика.
 */
internal fun List<ConnectionRecord>.profileOrder(delays: Map<String, Int>?): List<ConnectionRecord> =
    sortedWith(
        compareBy<ConnectionRecord> { it.source.orEmpty() }
            .thenBy { delays?.get(it.id) ?: Int.MAX_VALUE }
            .thenByDescending { it.favorite }
    )

/** Закрепить команды рядом с поиском, не дублируя их в конце каждого источника. */
@Composable
private fun ProfileActions(client: Client, records: List<ConnectionRecord>, onCompared: () -> Unit) {
    val running by remember(client) { derivedStateOf { client.status.running } }
    BoxWithConstraints(Modifier.fillMaxWidth()) {
        val icons = maxWidth >= 300.dp * LocalDensity.current.fontScale
        FlowRow(
            Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceEvenly,
        ) {
            Action("Подписки", icon = R.drawable.ic_layers.takeIf { icons }, flat = true, tone = Soft) {
                client.launch { client.sources() }
            }
            Action(
                "Сравнить",
                icon = R.drawable.ic_signal.takeIf { icons },
                flat = true,
                enabled = records.isNotEmpty(),
                tone = Soft,
            ) {
                client.launch {
                    if (running)
                        client.sheets.info(
                            "Сравнить задержку",
                            "Для новой проверки отключите VPN. Последние замеры видны в карточках серверов.",
                        )
                    else if (client.measure(records)) onCompared()
                }
            }
            Action("QR с ПК", icon = R.drawable.ic_qr.takeIf { icons }, flat = true, tone = Soft) {
                client.system(DeviceAction.Scan)
            }
        }
    }
}

/** Пока поле в фокусе, освобождаем место для списка. Выход из ввода сохраняет выборку для сравнения. */
@Composable
internal fun ProfilesScreen(
    client: Client,
    searching: Boolean,
    onSearchingChange: (Boolean) -> Unit,
) {
    val data = client.data
    val large = LocalDensity.current.fontScale > 1.22f
    val focus = LocalFocusManager.current
    fun finishSearch() = focus.clearFocus()
    BackHandler(
        enabled = searching && client.page == Section.Profiles && client.sheets.current == null,
        onBack = ::finishSearch,
    )
    var query by rememberSaveable { mutableStateOf("") }
    var favorites by rememberSaveable { mutableStateOf(false) }
    val sources = remember(data.revision) { data.subscriptions.associateBy { it.id } }
    val running by remember(client) { derivedStateOf { client.status.running } }
    val active =
        remember(client.snapshot?.revision) {
            client.snapshot?.connections.orEmpty().associateBy { it.id }
        }
    var delays by remember(data.revision, running) { mutableStateOf<Map<String, Int>?>(null) }
    val ordered = remember(data.revision, delays) { data.connections.profileOrder(delays) }
    val matches = matchingServers(data, ordered, query, favorites)
    val records = matches.orEmpty()
    val groups = remember(records) { records.groupBy { it.source } }
    val list = rememberLazyListState()
    /** Пропуски, ограничения и истёкшие подписки не должны давать приоритет по старому замеру. */
    fun sortByDelay() {
        val latest = buildMap<String, Int> {
            for (record in data.eligible()) {
                val reading = client.reading(record, active)
                if (reading?.available == true) put(record.id, reading.milliseconds)
            }
        }
        if (latest.isEmpty()) {
            client.say("Нет успешных замеров. Проверьте подключения.")
            return
        }
        delays = latest
        list.requestScrollToItem(0)
    }
    Column(Modifier.fillMaxSize().padding(horizontal = 17.dp)) {
        Row(
            Modifier.fillMaxWidth().padding(vertical = 5.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(7.dp),
        ) {
            if (searching)
                Box(Modifier.rotate(180f)) {
                    IconAction(R.drawable.ic_arrow, "Вернуться к подключениям", action = ::finishSearch)
                }
            Box(Modifier.weight(1f).onFocusChanged { onSearchingChange(it.hasFocus) }) {
                SearchInput(
                    query,
                    if (large) "Найти сервер" else "Название, страна или источник",
                    onSearch = ::finishSearch,
                ) {
                    query = it
                    list.requestScrollToItem(0)
                }
            }
            IconAction(
                R.drawable.ic_star,
                if (favorites) "Показать все подключения" else "Только избранные",
                if (favorites) Amber else Soft,
            ) {
                favorites = !favorites
                list.requestScrollToItem(0)
            }
        }
        if (!searching) ProfileActions(client, records) { sortByDelay() }
        LazyColumn(
            Modifier.fillMaxWidth().weight(1f),
            state = list,
            contentPadding = PaddingValues(bottom = 24.dp),
        ) {
            if (!searching && client.pending) item { PendingChanges(client) }
            else if (!searching && running)
                item {
                    Caption(
                        "Для правки реквизитов отключите VPN.",
                        Modifier.padding(vertical = 9.dp),
                        Soft,
                    )
                }
            if (matches == null) item { LinearProgressIndicator(Modifier.fillMaxWidth()) }
            else if (records.isEmpty())
                item {
                    Spacer(Modifier.height(16.dp))
                    Caption(
                        if (data.connections.isEmpty())
                            "Добавьте подписку, ручной прокси или перенесите подключения с ПК."
                        else "Совпадений нет. Измените поиск или фильтр избранного."
                    )
                    if (data.connections.isEmpty() && !searching)
                        Action(
                            "Добавить подключение",
                            Modifier.fillMaxWidth().padding(top = 12.dp),
                            R.drawable.ic_plus,
                            primary = true,
                        ) {
                            client.launch { client.addConnection() }
                        }
                }
            groups.forEach { (id, items) ->
                val source = sources[id]
                item(key = "header/${id.orEmpty()}") {
                    Spacer(Modifier.height(7.dp))
                    val title = source?.name ?: "Свои подключения"
                    Heading("$title · ${items.size}") {
                        if (items.size > 1)
                            Action(if (delays == null) "По задержке" else "По умолчанию", flat = true) {
                                if (delays == null) sortByDelay()
                                else {
                                    delays = null
                                    list.requestScrollToItem(0)
                                }
                            }
                    }
                    Spacer(Modifier.height(6.dp))
                }
                itemsIndexed(items, key = { _, server -> "server/" + server.id }) { index, server ->
                    val first = if (index == 0) 16.dp else 0.dp
                    val last = if (index == items.lastIndex) 16.dp else 0.dp
                    val reading = client.reading(server, active)
                    val issue =
                        client.status.restriction(server.id)
                            ?: when {
                                source?.expired(System.currentTimeMillis() / 1000) == true ->
                                    "Истёк доступ"
                                reading?.available == false -> "Нет ответа"
                                else -> null
                            }
                    Column(
                        Modifier.fillMaxWidth()
                            .clip(RoundedCornerShape(first, first, last, last))
                            .background(Panel)
                    ) {
                        if (index > 0) DividerLine()
                        Row(
                            Modifier.fillMaxWidth().heightIn(min = 67.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Row(
                                Modifier.weight(1f)
                                    .clickable {
                                        if (searching) finishSearch()
                                        client.launch { client.serverInfo(server.id) }
                                    }
                                    .padding(start = 13.dp, top = 12.dp, bottom = 12.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                            ) {
                                CountryFlag(server.country)
                                Column(Modifier.weight(1f)) {
                                    Text(
                                        server.name,
                                        color = Fore,
                                        fontSize = 14.sp,
                                        fontWeight = FontWeight.Bold,
                                        maxLines = 2,
                                        lineHeight = 19.sp,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                    Caption(
                                        listOfNotNull(
                                                countryName(server.country),
                                                server.server.description,
                                            )
                                            .joinToString(" · "),
                                        size = 12,
                                        lines = if (large) 4 else 2,
                                    )
                                    if (large) Measurement(issue, reading, running)
                                }
                                if (!large) Measurement(issue, reading, running)
                            }
                            IconAction(
                                R.drawable.ic_star,
                                (if (server.favorite) "Убрать из избранного" else "В избранное") +
                                    " · " +
                                    server.name,
                                if (server.favorite) Amber else Hint,
                            ) {
                                client.launch { client.favorite(server.id) }
                            }
                        }
                    }
                }
            }
        }
    }
}

/** Показать причину недоступности вместо устаревшей задержки. */
@Composable
private fun Measurement(issue: String?, reading: ExitReading?, running: Boolean) {
    if (issue == null && reading == null) return
    Column(horizontalAlignment = Alignment.End) {
        if (issue != null) Caption(issue, Modifier.widthIn(max = 100.dp), Amber, 11)
        else if (reading != null) DelayLabel(reading.milliseconds)
        if (!running && reading != null && (issue == null || !reading.available)) {
            val stamp =
                remember(reading.time) {
                    DateTimeFormatter.ofPattern("dd.MM · HH:mm").withZone(ZoneId.systemDefault())
                        .format(Instant.ofEpochSecond(reading.time))
                }
            Caption(stamp, size = 11)
        }
    }
}

/** Показать флаг, если код известен, иначе нейтральную пиктограмму. */
@Composable
internal fun CountryFlag(code: String?) {
    val status = remember(code) { Status(countryCode = code) }
    if (status.country == null) Symbol(R.drawable.ic_globe, Soft, 22)
    else Text(status.countryWithFlag.substringBefore('\u00a0'), fontSize = 21.sp)
}

/** Обновлённая запись с тем же ключом не наследует адрес и задержку прежнего сервера. */
internal fun Client.reading(
    server: ConnectionRecord,
    index: Map<String, ConnectionRecord>? = null,
): ExitReading? {
    if (!status.running) return checks[server.id]
    val active =
        if (index == null) snapshot?.connections?.find { it.id == server.id }
        else index[server.id]
    if (active?.server != server.server || status.restriction(server.id) != null) return null
    return status.checks[server.id]
}

/** Показать сведения только об успешно подтверждённом выходе и время последней попытки. */
@Composable
internal fun ReadingProperties(reading: ExitReading) {
    if (reading.available) {
        Property("Внешний IP", reading.ip ?: "Не определён")
        DividerLine()
        Property("Страна", Status(countryCode = reading.country).countryWithFlag)
        DividerLine()
        Property("Задержка", "${reading.milliseconds} мс", Mint)
    } else Property("Состояние", reading.failure ?: "Нет ответа", Amber)
    DividerLine()
    Property(
        "Проверено",
        DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT)
            .format(Date(reading.time * 1000)),
    )
}

/** Отделить результат последней попытки от адреса и свойств профиля. */
@Composable
private fun ServerMeasurement(reading: ExitReading) {
    val instant = Date(reading.time * 1000)
    val time = DateFormat.getTimeInstance(DateFormat.SHORT).format(instant)
    val day = DateFormat.getDateInstance(DateFormat.SHORT).format(instant)
    if (LocalDensity.current.fontScale > 1.22f) {
        CardGroup(background = Field) { ReadingProperties(reading) }
        return
    }
    Row(
        Modifier.fillMaxWidth().height(IntrinsicSize.Min),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        CardGroup(Modifier.weight(1f).fillMaxHeight(), Field) {
            Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(5.dp)) {
                Caption("Задержка")
                if (reading.available) Title("${reading.milliseconds} мс", color = Mint)
                else Title("Нет ответа", size = 16, color = Amber)
            }
        }
        CardGroup(Modifier.weight(1f).fillMaxHeight(), Field) {
            Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(5.dp)) {
                Caption("Проверено")
                Title(time)
                Caption(day, size = 12)
            }
        }
    }
    if (!reading.available) reading.failure?.let { Notice(it, Amber) }
    else
        CardGroup(background = Field) {
            Property("Внешний IP", reading.ip ?: "Не определён")
            DividerLine()
            Property("Страна", Status(countryCode = reading.country).countryWithFlag)
        }
}

/** Сохранить только отметку избранного, не переключая активный VPN. */
private suspend fun Client.favorite(id: String) {
    save(
        data.copy(
            connections =
                data.connections.map { if (it.id == id) it.copy(favorite = !it.favorite) else it }
        ),
        deferred = true,
    )
}

/** Показать источник сервера, связанные назначения и доступные команды. */
private suspend fun Client.serverInfo(id: String) {
    val server = data.connections.firstOrNull { it.id == id } ?: return
    sheets.show(
        server.name,
        "Назначить группе",
        cancel = true,
        secure = true,
        commit = { assignRoute(id) },
    ) {
        val item = data.connections.find { it.id == id } ?: return@show
        val source = data.subscriptions.find { it.id == item.source }
        val expired = source?.expired(System.currentTimeMillis() / 1000) == true
        val reading = if (expired) null else reading(item)
        Row(
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            CountryFlag(item.country)
            Title(
                listOfNotNull(countryName(item.country), item.server.description).joinToString(" · "),
                Modifier.weight(1f),
                16,
            )
        }
        when {
            expired -> Notice("Срок подписки истёк. Обновите список серверов.", Amber)
            reading != null -> ServerMeasurement(reading)
            else -> Caption(status.restriction(id) ?: "Пока нет измерений.")
        }
        CardGroup(background = Field) {
            Property("Источник", source?.name ?: "Свой профиль")
            DividerLine()
            Property(
                "Группы",
                data.affected(setOf(id)).joinToString { it.name }.ifEmpty { "Нет групп" },
            )
        }
        CardGroup(background = Field) {
            Entry(
                "Проверить выход",
                if (status.running) "Отключите VPN для новой проверки" else "Измерить задержку и узнать IP",
                R.drawable.ic_signal,
                Sky,
                enabled = !status.running && !expired,
            ) {
                launch { measure(listOf(item)) }
            }
            DividerLine()
            Entry(
                if (item.favorite) "Убрать из избранного" else "В избранное",
                icon = R.drawable.ic_star,
                tone = Amber,
            ) {
                launch { favorite(id) }
            }
            if (item.manual) {
                DividerLine()
                Entry("Изменить профиль", icon = R.drawable.ic_edit, enabled = !status.running) {
                    launch { if (editProfile(item)) sheets.dismiss() }
                }
                DividerLine()
                Entry(
                    "Удалить",
                    icon = R.drawable.ic_close,
                    tone = Rose,
                    enabled = !status.running,
                ) {
                    launch { if (removeProfile(item)) sheets.dismiss() }
                }
            } else if (source != null) {
                DividerLine()
                Entry("Управление подпиской", source.name, R.drawable.ic_layers) {
                    sheets.dismiss()
                    launch { sourceInfo(source) }
                }
            }
        }
    }
}

/** Открыть редактор с предложенным сервером. Отмена на любом этапе сохраняет назначения. */
private suspend fun Client.assignRoute(id: String): Boolean {
    val before = data
    if (before.eligible().none { it.id == id })
        throw DisplayIssue("Срок подписки истёк. Обновите список серверов.")
    val groups = listOf(before.rest) + before.groups.filterNot { it.alwaysDirect }
    val options = groups.map { it.id to it.name } + ("" to "Новая группа…")
    val key = sheets.choose("Назначить группе", options) ?: return false
    if (before.revision != data.revision)
        throw DisplayIssue("Настройки изменились. Откройте список групп заново.")
    val saved = editGroup(groups.find { it.id == key }, suggestedServer = id)
    if (saved) go(Section.Routes)
    return saved
}

/** Показать затронутые маршруты и предложить замену перед удалением. */
private suspend fun Client.removeProfile(item: ConnectionRecord): Boolean {
    requireIdle()
    val before = data
    val affected = before.affected(setOf(item.id))
    val options = before.eligible().filter { it.id != item.id }.map { it.id to before.display(it) }
    var replacement by mutableStateOf("")
    val choices = listOf("" to "Приостановить группы") + options
    return sheets.show(
        "Удалить «${item.name}»?",
        "Удалить",
        cancel = true,
        secure = true,
        compact = affected.isEmpty(),
        commit = {
            save(before.removeConnection(item.id, replacement.ifEmpty { null }))
            true
        },
    ) {
        if (affected.isEmpty()) Caption("Связанных групп нет.")
        else {
            Caption("Затронуты группы «" + affected.joinToString("», «") { it.name } + "».")
            Picker("Назначения", choices.first { it.first == replacement }.second) {
                launch {
                    sheets.choose("Чем заменить", choices, replacement)?.let { replacement = it }
                }
            }
            Notice("Замена может изменить расход и видимый IP.", Amber)
        }
    }
}

/** В один момент проверяется только один сервер. Выход из панели отменяет оставшиеся пробы. */
private suspend fun Client.measure(records: List<ConnectionRecord>): Boolean {
    requireIdle()
    val before = data
    val blocked = withContext(Dispatchers.IO) { Vault.traffic(context).restrictions(before).closed }
    val allowed = before.eligible().mapTo(hashSetOf()) { it.id } - blocked
    val rows = records.filter { it.id in allowed }
    if (rows.isEmpty())
        throw DisplayIssue("Нет доступных серверов. Проверьте лимиты и срок действия.")
    if (
        rows.any { it.server.scheme == "http" } &&
            !sheets.confirm(
                "Проверка HTTP",
                "Данные входа HTTP передаются до прокси без шифрования.",
                "Проверить",
            )
    )
        return false
    var completed by mutableIntStateOf(0)
    var succeeded by mutableIntStateOf(0)
    var finished by mutableStateOf(false)
    coroutineScope {
        val probing =
            this.launch {
                for (server in rows) {
                    if (Tunnel.state.running || data.revision != before.revision) break
                    val result = suspendCancellableCoroutine<ExitReading> { continuation ->
                        val task =
                            Tunnel.test(context, server.server) { value ->
                                if (continuation.isActive) continuation.resume(value)
                            }
                        continuation.invokeOnCancellation { task.cancel(false) }
                    }
                    if (Tunnel.state.running || data.revision != before.revision) break
                    checks[server.id] = result
                    if (result.available) succeeded++
                    completed++
                }
                finished = true
            }
        try {
            sheets.show("Проверка выходов", "Закрыть", secure = true, compact = true) {
                if (!finished && completed < rows.size) {
                    Title(rows[completed].name, size = 16)
                    LinearProgressIndicator(
                        progress = { completed.toFloat() / rows.size },
                        modifier = Modifier.fillMaxWidth(),
                        color = Mint,
                    )
                    Caption("Проверяем сервер ${completed + 1} из ${rows.size}")
                    Caption("Если закрыть окно, проверка остановится.")
                } else if (completed == 1 && rows.size == 1) {
                    checks[rows.single().id]?.let { ServerMeasurement(it) }
                } else {
                    if (completed < rows.size) Notice("Проверка остановлена.", Amber)
                    CardGroup(background = Field) {
                        Property("Проверено", "$completed из ${rows.size}")
                        DividerLine()
                        Property("Доступно", succeeded.toString(), Mint)
                        DividerLine()
                        Property("Нет ответа", (completed - succeeded).toString())
                    }
                }
                if (records.size > rows.size)
                    Caption("Пропущено из-за ограничений или срока подписки · ${records.size - rows.size}")
            }
        } finally {
            probing.cancel()
        }
    }
    return completed == rows.size && succeeded > 0 && rows.size > 1 &&
        data.revision == before.revision && !Tunnel.state.running
}
