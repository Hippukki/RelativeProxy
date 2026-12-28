// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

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
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import java.text.DateFormat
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

/** Один запрос на всю подписку. LazyColumn создаёт элементы только для видимой части результата. */
@Composable
internal fun ProfilesScreen(client: Client) {
    val data = client.data
    val large = androidx.compose.ui.platform.LocalDensity.current.fontScale > 1.22f
    var query by rememberSaveable { mutableStateOf("") }
    var favorites by rememberSaveable { mutableStateOf(false) }
    val sources = remember(data.revision) { data.subscriptions.associateBy { it.id } }
    val ordered =
        remember(data.revision, client.checks.toMap()) {
            data.connections.sortedWith(
                compareBy<ConnectionRecord> { it.source.orEmpty() }
                    .thenByDescending { it.favorite }
                    .thenBy {
                        client.checks[it.id]?.takeIf { read -> read.available }?.milliseconds
                            ?: Int.MAX_VALUE
                    }
            )
        }
    val matches = matchingServers(data, ordered, query, favorites)
    val records = matches.orEmpty()
    val groups = remember(records) { records.groupBy { it.source } }
    val list = rememberLazyListState()
    Column(Modifier.fillMaxSize().padding(horizontal = 17.dp)) {
        Row(
            Modifier.fillMaxWidth().padding(vertical = 5.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(7.dp),
        ) {
            Box(Modifier.weight(1f)) {
                SearchInput(query, if (large) "Найти сервер" else "Название, страна или источник") {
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
        LazyColumn(
            Modifier.fillMaxSize(),
            state = list,
            contentPadding = PaddingValues(bottom = 24.dp),
        ) {
            if (client.pending) item { PendingChanges(client) }
            else if (client.status.running)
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
                    if (data.connections.isEmpty())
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
                    Heading(source?.name ?: "Свои подключения") {
                        if (source != null)
                            Action("Управление", icon = R.drawable.ic_settings, flat = true) {
                                client.launch { client.sourceInfo(source) }
                            }
                        else
                            Action("Сканировать QR", icon = R.drawable.ic_qr, flat = true) {
                                client.system(DeviceAction.Scan)
                            }
                    }
                    Spacer(Modifier.height(6.dp))
                }
                itemsIndexed(items, key = { _, server -> "server/" + server.id }) { index, server ->
                    val first = if (index == 0) 16.dp else 0.dp
                    val last = if (index == items.lastIndex) 16.dp else 0.dp
                    val current = server.id == data.activeId
                    val selected = if (current) Selected else Panel
                    val reading = client.reading(server)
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
                            .background(selected)
                    ) {
                        if (index > 0) DividerLine()
                        Row(
                            Modifier.fillMaxWidth().heightIn(min = 67.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Row(
                                Modifier.weight(1f)
                                    .clickable { client.launch { client.serverInfo(server.id) } }
                                    .padding(start = 13.dp, top = 12.dp, bottom = 12.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                            ) {
                                CountryFlag(server.country)
                                Column(Modifier.weight(1f)) {
                                    Text(
                                        server.name + if (current) " ✓" else "",
                                        color = if (current) Mint else Fore,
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
                                    if (large) Measurement(issue, reading)
                                }
                                if (!large) Measurement(issue, reading)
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
            item {
                FlowRow(
                    Modifier.fillMaxWidth().padding(top = 12.dp),
                    horizontalArrangement = Arrangement.SpaceEvenly,
                ) {
                    Action("Подписки", icon = R.drawable.ic_layers, flat = true) {
                        client.launch { client.sources() }
                    }
                    if (!client.status.running && records.isNotEmpty())
                        Action("Сравнить задержку", icon = R.drawable.ic_signal, flat = true) {
                            client.launch { client.measure(records) }
                        }
                    if (null !in groups)
                        Action("Сканировать QR", icon = R.drawable.ic_qr, flat = true) {
                            client.system(DeviceAction.Scan)
                        }
                }
            }
        }
    }
}

/** Показать причину недоступности вместо устаревшей задержки. */
@Composable
private fun Measurement(issue: String?, reading: ExitReading?) {
    if (issue != null) Caption(issue, Modifier.widthIn(max = 100.dp), Amber, 11)
    else if (reading != null) DelayLabel(reading.milliseconds)
}

/** Показать флаг, если код известен, иначе нейтральную пиктограмму. */
@Composable
internal fun CountryFlag(code: String?) {
    val status = remember(code) { Status(countryCode = code) }
    if (status.country == null) Symbol(R.drawable.ic_globe, Soft, 22)
    else Text(status.countryWithFlag.substringBefore('\u00a0'), fontSize = 21.sp)
}

/** Обновлённая запись с тем же ключом не наследует адрес и задержку прежнего сервера. */
internal fun Client.reading(server: ConnectionRecord): ExitReading? {
    if (!status.running) return checks[server.id]
    val active = snapshot?.connections?.find { it.id == server.id } ?: return null
    if (active.server != server.server || status.restriction(server.id) != null) return null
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
        "Выбрать",
        cancel = true,
        secure = true,
        commit = { chooseProfile(id) },
    ) {
        val item = data.connections.find { it.id == id } ?: return@show
        val source = data.subscriptions.find { it.id == item.source }
        val reading = reading(item)
        Row(
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            CountryFlag(item.country)
            Title(item.server.description, Modifier.weight(1f), 16)
            if (reading?.available == true) DelayLabel(reading.milliseconds)
        }
        CardGroup(background = Field) {
            Property("Источник", source?.name ?: "Свой профиль")
            DividerLine()
            Property(
                "Используют",
                data.affected(setOf(id)).joinToString { it.name }.ifEmpty { "Нет групп" },
            )
            DividerLine()
            if (reading != null) ReadingProperties(reading)
            else Property("Проверка", status.restriction(id) ?: "Нет измерений")
        }
        if (source?.expired(System.currentTimeMillis() / 1000) == true)
            Notice("Срок подписки истёк.", Amber)
        CardGroup(background = Field) {
            Entry(
                "Проверить выход",
                "Контрольный запрос",
                R.drawable.ic_signal,
                Sky,
                enabled = !status.running,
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

/** Проверить пересечение с резервом и подтвердить режим использования сервера. */
private suspend fun Client.chooseProfile(id: String): Boolean {
    val before = data
    val item =
        before.eligible().find { it.id == id }
            ?: throw DisplayIssue("Срок подписки истёк. Обновите список серверов.")
    var single by mutableStateOf(before.single)
    val reviewed = status.running
    val accepted =
        sheets.show(
            "Выбрать «${item.name}»?",
            if (reviewed) "Сохранить" else "Выбрать",
            cancel = true,
            secure = true,
            commit = {
                val resume = !single && before.allGroups.any { it.target == "active" && it.paused }
                fun updated(group: RouteGroup) =
                    if (resume && group.target == "active") group.copy(paused = false) else group
                val next =
                    before.copy(
                        activeId = item.id,
                        single = single,
                        groups = before.groups.map(::updated),
                        rest = updated(before.rest),
                    )
                if (
                    !single &&
                        next.allGroups.any { it.target == "active" && next.overlapsBackup(it) }
                )
                    throw DisplayIssue(
                        "В одной из групп этот профиль уже выбран резервным. Сначала измените резерв."
                    )
                if (status.running != reviewed)
                    throw DisplayIssue("Сеанс изменился. Откройте выбор ещё раз.")
                save(next, deferred = reviewed)
                true
            },
        ) {
            if (status.running)
                Notice("Новый выбор начнёт действовать после переподключения.", Amber)
            Segments(listOf("По правилам", "Одно подключение"), if (single) 1 else 0) {
                single = it == 1
            }
            val impacted =
                before.allGroups.filter {
                    !it.alwaysDirect && (single || it.target == "active" || before.single)
                }
            Caption(
                if (single) "Останутся безусловные прямые исключения. Все группы сохранятся."
                else
                    "Сервер будет использоваться в назначениях «Активный профиль». Остальные назначения сохранятся."
            )
            if (!single && impacted.any { it.target == "active" && it.paused })
                Notice("Приостановленные назначения активного профиля возобновятся.", Amber)
            if (impacted.isNotEmpty()) Caption("Затронуты · " + impacted.joinToString { it.name })
            if (item.server.isProxy && impacted.isNotEmpty())
                Notice("Возможен расход платного пакета прокси.", Amber)
        }
    if (accepted) go(Section.Home)
    return accepted
}

/** Показать затронутые маршруты и предложить замену перед удалением. */
private suspend fun Client.removeProfile(item: ConnectionRecord): Boolean {
    requireIdle()
    val before = data
    val affected = before.affected(setOf(item.id))
    val options = before.eligible().filter { it.id != item.id }.map { it.id to before.display(it) }
    var replacement by mutableStateOf("")
    val choices = listOf("" to "Приостановить маршруты") + options
    return sheets.show(
        "Удалить «${item.name}»?",
        "Удалить",
        cancel = true,
        secure = true,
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
private suspend fun Client.measure(records: List<ConnectionRecord>) {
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
        return
    var progress by mutableStateOf("Начинаем проверку…")
    var finished by mutableStateOf(false)
    coroutineScope {
        val probing =
            this.launch {
                for ((index, server) in rows.withIndex()) {
                    if (Tunnel.state.running || data.revision != before.revision) break
                    progress = "Сервер ${index + 1} из ${rows.size} · ${server.name}"
                    val result = suspendCancellableCoroutine { continuation ->
                        val task =
                            Tunnel.test(context, server.server) { value ->
                                if (continuation.isActive) continuation.resume(value)
                            }
                        continuation.invokeOnCancellation { task.cancel(false) }
                    }
                    if (Tunnel.state.running || data.revision != before.revision) break
                    checks[server.id] = result
                }
                finished = true
                progress =
                    if (rows.size == 1)
                        checks[rows[0].id]?.let {
                            if (it.available) "${it.milliseconds} мс"
                            else it.failure ?: "Нет ответа"
                        } ?: "Проверка остановлена"
                    else "Проверено · " + rows.count { it.id in checks }
            }
        try {
            sheets.show("Проверка выходов", "Закрыть", secure = true) {
                if (!finished) LinearProgressIndicator(Modifier.fillMaxWidth())
                Caption(progress, tone = Fore)
            }
        } finally {
            probing.cancel()
        }
    }
}
