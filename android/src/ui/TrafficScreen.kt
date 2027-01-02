// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext

/** Отобразить собственный расход пакета с учётом даты начала периода и доступности истории. */
internal fun TrafficSeed.summary(limit: TrafficLimit): String {
    if (unavailable)
        return "История недоступна · " +
            if (limit.stop) "подключение приостановлено" else "расход неизвестен"
    if (!recorded && used == 0L)
        return "Пакет " + TrafficDates.format(limit.bytes) + " · нет данных о расходе"
    val amount = TrafficDates.format(used) + " из " + TrafficDates.format(limit.bytes)
    return amount +
        when {
            used >= limit.bytes && limit.stop -> " · Остановлено"
            used >= limit.bytes -> " · Лимит исчерпан"
            else -> " · Осталось " + TrafficDates.format(limit.bytes - used)
        }
}

/**
 * Готовые данные для переключения периода без повторного чтения архива.
 *
 * @property history Снимок дневных записей и пакетов.
 * @property installed Подписи приложений при расчёте списков.
 * @property periods Все направления по началу периода без фильтра подключений.
 * @property filteredDirection Направление выбранного профиля или null для общего отчёта.
 * @property filtered Срезы выбранного профиля по началу периода.
 */
private class Report(
    val history: TrafficHistory,
    val installed: Map<String, String>,
    val periods: Map<LocalDate, Map<String, TrafficSlice>>,
    val filteredDirection: String?,
    val filtered: Map<LocalDate, TrafficSlice>,
)

private val directions = mapOf("proxy" to "Прокси", "vpn" to "VPN", "direct" to "Напрямую")
private val breakdowns = listOf("Группы", "Сервисы", "Приложения")

/** При смене профиля пересчитать только его разбивку. Ошибка одного периода не скрывает остальные. */
private fun ClientSettings.report(
    history: TrafficHistory,
    installed: Map<String, String>,
    direction: String?,
    profile: String?,
    previous: Report?,
): Report {
    val saved = previous?.takeIf { it.history === history && it.installed === installed }
    val periods =
        saved?.periods ?: history.periods.mapValues { (_, days) ->
            runCatching {
                directions.keys.associateWith { trafficSlice(days, it, null, installed) }
            }.getOrDefault(emptyMap())
        }
    val filtered =
        if (direction == null || profile == null) emptyMap()
        else history.periods.filterKeys { periods[it]?.containsKey(direction) == true }
            .mapValues { (_, days) -> trafficSlice(days, direction, profile, installed) }
    return Report(history, installed, periods, direction, filtered)
}

/** При просмотре новой редакции не пересчитывать расход текущего сеанса по будущим датам. */
@Composable
internal fun TrafficScreen(client: Client) {
    val applied = client.applied
    val names = remember(applied.revision) { applied.connections.associate { it.id to it.name } }
    val budgets = remember(applied.revision) { applied.limits.filter { it.profile in names } }
    val direction = client.trafficDirection
    val range = client.trafficRange
    val layout = rememberLazyListState()
    val today by
        whileVisible(LocalDate.now()) {
            while (true) {
                value = LocalDate.now()
                delay(30000)
            }
        }
    val billing = budgets.find { it.profile == client.billingProfile } ?: budgets.firstOrNull()
    val since =
        client.openedPeriod?.takeIf { it.current(applied, today) }?.start
            ?: TrafficDates.period(today, billing?.day ?: 1)
    val start =
        when (range) {
            0 -> today
            1 -> today.minusDays(6)
            else -> since
        }
    val period =
        if (billing == null) "Месяц" else "С " + since.format(DateTimeFormatter.ofPattern("dd.MM"))
    val periods = listOf("Сегодня", "7 дней", period)
    val requested = client.trafficProfile
    val installed = client.installed
    val filteredDirection = direction.takeIf { requested != null }
    val report by
        key(today, since, applied.revision) {
            val history by
                whileVisible<TrafficHistory?>(null, client.refreshTraffic, client.status.running) {
                    do {
                        value =
                            withContext(Dispatchers.IO) {
                                Vault.traffic(client.context).history(today, since, budgets)
                            }
                        if (!client.status.running) break
                        delay(4000)
                    } while (true)
                }
            val snapshot = history
            produceState<Report?>(null, snapshot, installed, requested, filteredDirection) {
                if (snapshot != null) {
                    val previous = value
                    value =
                        withContext(Dispatchers.Default) {
                            applied.report(snapshot, installed, filteredDirection, requested, previous)
                        }
                }
            }
        }
    val summaries = report?.periods?.get(start)
    val slice =
        if (requested != null && report?.filteredDirection == direction) report?.filtered?.get(start)
        else summaries?.get(direction)
    // До готовности нового фильтра подпись и суммы остаются от одного и того же отчёта.
    val profile = if (slice == null) requested else slice.profile
    val switching = profile != requested
    val profiles = slice?.profiles.orEmpty()
    val proxies = remember(client.data.revision, profile) {
        client.data.connections.filter { it.server.isProxy }.sortedByDescending { it.id == profile }
    }
    val connection = profile ?: profiles.singleOrNull()
    val selected = applied.connections.find { it.id == connection }
    val title =
        if (selected == null) directions.getValue(direction)
        else selected.name + " · " + selected.server.description
    val breakdown = client.trafficBreakdown
    val data = slice?.lists?.get(breakdown)
    val periodTotal = slice?.total?.total
    val accent = trafficAccent(direction)
    val detailState = rememberSaveableStateHolder()
    var details by rememberSaveable { mutableStateOf(false) }
    var focusSearch by rememberSaveable { mutableStateOf(false) }

    if (client.showPackageStart) {
        SideEffect {
            layout.requestScrollToItem(0)
            details = false
            client.showPackageStart = false
        }
    }
    // Короткий список загрузки ограничил бы восстановленный индекс последней видимой строкой.
    val restoring = remember(layout) {
        !client.showPackageStart &&
            (layout.firstVisibleItemIndex > 0 || layout.firstVisibleItemScrollOffset > 0)
    }
    if (restoring && report == null) {
        LinearProgressIndicator(Modifier.fillMaxWidth())
        return
    }

    /** Сохранить возможность узнать прежний профиль без показа полного ключа. */
    fun label(id: String) = names[id] ?: "Прежний профиль · " + id.take(6)

    LazyColumn(
        state = layout,
        contentPadding = PaddingValues(17.dp, 4.dp, 17.dp, 22.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        item("periods") {
            Segments(periods, range) { choice ->
                client.openedPeriod = null
                client.trafficRange = choice
            }
        }
        if (range == 2 && billing != null && budgets.size > 1)
            item("billing") {
                Picker("Расчётный период", names.getValue(billing.profile)) {
                    client.launch {
                        client.sheets
                            .choose(
                                "Период профиля",
                                budgets.map { it.profile to names.getValue(it.profile) },
                                billing.profile,
                            )
                            ?.let {
                                client.billingProfile = it
                                client.trafficProfile = null
                                client.openedPeriod = null
                            }
                    }
                }
            }
        item("directions") {
            DirectionCards(summaries, direction) {
                if (direction != it) {
                    client.trafficDirection = it
                    client.trafficProfile = null
                }
            }
        }
        if (profiles.size > 1 || profile != null || switching)
            item("profile") {
                Picker(
                    if (switching) "Подключение · обновляем…" else "Подключение",
                    profile?.let(::label) ?: "Все подключения",
                    enabled = slice != null && !switching,
                ) {
                    client.launch {
                        val choices =
                            listOf("" to "Все подключения") + profiles.map { it to label(it) }
                        client.sheets.choose("Подключение", choices, profile.orEmpty())?.let {
                            client.trafficProfile = it.ifBlank { null }
                        }
                    }
                }
            }
        item("chart") {
            Box(Modifier.fillMaxWidth().animateContentSize(tween(190))) {
                when {
                    report == null ->
                        CardGroup {
                            Box(
                                Modifier.fillMaxWidth().height(if (start == today) 96.dp else 212.dp),
                                contentAlignment = Alignment.Center,
                            ) {
                                LinearProgressIndicator(Modifier.fillMaxWidth(.65f))
                            }
                        }
                    slice == null ->
                        Notice("Не удалось прочитать историю. Проверьте доступ к хранилищу.", Rose)
                    slice.total == null -> Caption("Нет данных за выбранный период.")
                    else -> TrafficChart(title, slice.points, accent, "$direction/$profile/$range")
                }
            }
        }
        if (client.pending) item("pending") { PendingChanges(client) }
        if (direction == "proxy") {
            if (proxies.isEmpty())
                item("no-proxy") { Caption("Добавьте HTTP/HTTPS-профиль для настройки пакета.") }
            items(proxies, key = { "budget/" + it.id }) { proxy ->
                val limit = budgets.find { it.profile == proxy.id }
                val saved = client.data.limits.find { it.profile == proxy.id }
                val caption =
                    when {
                        limit == null -> "Предупреждение и остановка"
                        proxy.id in client.status.unavailable -> "Приостановлено · архив недоступен"
                        report == null -> "Обновляем расход…"
                        else -> report?.history?.budgets?.get(proxy.id)?.summary(limit) ?: "Нет данных"
                    }
                CardGroup {
                    Entry(
                        proxy.name +
                            if (limit == null) " · Задать лимит"
                            else " · Лимит " + TrafficDates.format(limit.bytes),
                        caption + if (limit != saved) " · После переподключения" else "",
                        R.drawable.ic_stats,
                        Amber,
                    ) {
                        client.launch { client.editLimit(proxy, saved) }
                    }
                }
            }
        }
        if (data != null && periodTotal != null) {
            item("breakdown") {
                Heading("За весь период") {
                    Action(
                        "Поиск",
                        icon = R.drawable.ic_search,
                        flat = true,
                        enabled = data.rows.isNotEmpty(),
                    ) {
                        focusSearch = true
                        details = true
                    }
                }
            }
            item("tabs") {
                Segments(breakdowns, breakdown) { client.trafficBreakdown = it }
            }
            item("leaders") {
                CardGroup(Modifier.animateContentSize(tween(180))) {
                    if (data.rows.isEmpty())
                        Caption("Нет данных для разбивки.", Modifier.padding(13.dp))
                    else {
                        data.rows.take(3).forEach {
                            TrafficItemRow(it, accent)
                            DividerLine()
                        }
                        Action(
                            "Весь список · " + data.rows.size,
                            Modifier.fillMaxWidth(),
                            flat = true,
                        ) {
                            focusSearch = false
                            details = true
                        }
                    }
                }
            }
        }
        items(client.data.subscriptions, key = { "source/" + it.id }) { source ->
            CardGroup {
                Entry(
                    source.name,
                    "Данные поставщика отдельно от счётчика устройства",
                    R.drawable.ic_layers,
                    Sky,
                ) {
                    client.launch { client.sourceInfo(source) }
                }
            }
        }
        item("explanation") {
            Caption(
                "Расход на этом устройстве. Все три разбивки показывают один и тот же объём. " +
                    "Служебные запросы учитываются при наличии данных. Трафик вне VPN не учтён.",
                size = 12,
            )
        }
    }
    // После ошибки чтения или пустого нового дня список не должен открываться сам.
    if (details && report != null && periodTotal == null) SideEffect { details = false }
    if (details && data != null && periodTotal != null) {
        detailState.SaveableStateProvider(breakdown) {
            val scope = listOfNotNull(directions[direction], periods[range], profile?.let(::label))
            TrafficDetails(
                breakdowns[breakdown],
                scope.joinToString(" · "),
                periodTotal,
                data,
                accent,
                focusSearch,
            ) { details = false }
        }
    }
}

/** На узком экране или с крупным шрифтом итог переходит вправо от названия. */
@Composable
private fun DirectionCards(
    summaries: Map<String, TrafficSlice>?,
    direction: String,
    select: (String) -> Unit,
) {
    BoxWithConstraints(Modifier.fillMaxWidth()) {
        val stack = maxWidth < 286.dp * LocalDensity.current.fontScale
        FlowRow(
            Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
            maxItemsInEachRow = if (stack) 1 else 3,
        ) {
            directions.forEach { (key, name) ->
                val color = trafficAccent(key)
                val active = key == direction
                val total = summaries?.get(key)?.overall?.total
                Surface(
                    onClick = { select(key) },
                    modifier = Modifier.weight(1f).semantics { selected = active },
                    shape = RoundedCornerShape(14.dp),
                    color = if (active) color.copy(alpha = .09f) else Panel,
                    border = BorderStroke(1.dp, if (active) color else Line),
                ) {
                    FlowRow(
                        Modifier.fillMaxWidth().padding(8.dp),
                        maxItemsInEachRow = if (stack) 2 else 1,
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                        itemVerticalAlignment = Alignment.CenterVertically,
                    ) {
                        Caption(name, tone = color, size = 12)
                        Title(
                            remember(total) { total?.let { TrafficDates.format(it) } ?: "—" },
                            size = 15,
                        )
                    }
                }
            }
        }
    }
}

/** Цвет направления на графике и в переключателе. */
private fun trafficAccent(key: String) =
    when (key) {
        "proxy" -> Amber
        "vpn" -> Sky
        else -> Mint
    }

/** Сверить накопленный объём с новым порогом и запросить отдельное подтверждение. */
internal suspend fun Client.editLimit(profile: ConnectionRecord, current: TrafficLimit?) {
    val before = data
    var number by
        mutableStateOf(
            (current?.bytes ?: 10_000_000_000L)
                .toBigDecimal()
                .movePointLeft(9)
                .stripTrailingZeros()
                .toPlainString()
        )
    var day by mutableStateOf((current?.day ?: 1).toString())
    var warn by mutableStateOf((current?.warn ?: 80).toString())
    var stop by mutableStateOf(current?.stop ?: true)
    var remove by mutableStateOf(false)
    val summary = current?.let {
        withContext(Dispatchers.IO) {
            Vault.traffic(context).seed(listOf(it), LocalDate.now()).single().summary(it)
        }
    }
    sheets.show(
        "Лимит · " + profile.name,
        "Проверить",
        cancel = true,
        secure = true,
        commit = {
            val limit =
                if (remove) null else TrafficLimit.fromInput(profile.id, number, day, warn, stop)
            val effect =
                if (limit == null) "Лимит будет снят. История сохранится."
                else {
                    val seed =
                        withContext(Dispatchers.IO) {
                            Vault.traffic(context).seed(listOf(limit), LocalDate.now()).single()
                        }
                    seed.summary(limit) +
                        if (limit.stop) ". При исчерпании остановятся все передачи этого профиля."
                        else ". Только предупреждение. Прокси продолжит работу."
                }
            val extra =
                if (status.running) "\nИзменение лимита вступит в силу после переподключения."
                else ""
            if (!sheets.confirm("Применить лимит?", effect + extra, "Сохранить")) false
            else {
                save(
                    before.copy(
                        limits =
                            before.limits.filterNot { it.profile == profile.id } +
                                listOfNotNull(limit)
                    ),
                    deferred = true,
                )
                true
            }
        },
    ) {
        if (summary != null) Notice(summary)
        Input("Размер пакета в ГБ", number, limit = 18, type = KeyboardType.Decimal) { number = it }
        Input("День начала периода · от 1 до 31", day, limit = 2, type = KeyboardType.Number) {
            day = it
        }
        Input("Предупредить при расходе, %", warn, limit = 3, type = KeyboardType.Number) {
            warn = it
        }
        SwitchRow("Остановить все передачи профиля при 100%", stop) { stop = it }
        if (current != null)
            SwitchRow("Удалить ограничение, оставить статистику", remove) { remove = it }
        val affected = before.affected(setOf(profile.id))
        if (affected.isNotEmpty())
            Caption("Затронуты группы · " + affected.joinToString { it.name })
        Caption(
            "1 ГБ = 1 000 000 000 байт. Из-за уже передаваемых данных и задержки измерений расход может немного превысить порог."
        )
    }
}
