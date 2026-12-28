// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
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
 * Согласованные данные экрана трафика для выбранного интервала.
 *
 * @property days Снимки расхода по календарным дням.
 * @property budgets Счётчики пакетов по ключу профиля.
 * @property failed Признак неполного чтения архива.
 */
private data class Report(
    val days: List<TrafficDay>,
    val budgets: Map<String, TrafficSeed>,
    val failed: Boolean,
)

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
    val report by
        key(start, today, applied.revision) {
            whileVisible<Report?>(null, client.refreshTraffic, client.status.running) {
                do {
                    value =
                        withContext(Dispatchers.IO) {
                            val archive = Vault.traffic(client.context)
                            val records = runCatching { archive.range(start, today) }
                            Report(
                                records.getOrDefault(emptyList()),
                                archive.seed(budgets, today).associateBy { it.profile },
                                records.isFailure,
                            )
                        }
                    if (!client.status.running) break
                    delay(4000)
                } while (true)
            }
        }
    val days = report?.days.orEmpty()
    val sections = mapOf("proxy" to "Прокси", "vpn" to "VPN", "direct" to "Напрямую")
    val rows = remember(days) { days.flatMap { it.rows.values }.groupBy { it.key.direction } }
    val matching = rows[direction].orEmpty()
    val ids = matching.map { it.key.profile }.distinct().toMutableList()
    client.trafficProfile?.takeIf { it !in ids && it in names }?.let(ids::add)
    val profile = client.trafficProfile?.takeIf { it in ids }
    val filtered = if (profile == null) matching else matching.filter { it.key.profile == profile }
    val server = names[filtered.map { it.key.profile }.distinct().singleOrNull()]
    val selected = applied.connections.find { it.id == filtered.firstOrNull()?.key?.profile }
    val title =
        if (server != null) server + " · " + selected?.server?.description
        else sections.getValue(direction)
    fun label(id: String) = names[id] ?: "Прежний профиль · " + id.take(6)
    LazyColumn(
        state = layout,
        contentPadding = PaddingValues(17.dp, 4.dp, 17.dp, 22.dp),
        verticalArrangement = Arrangement.spacedBy(13.dp),
    ) {
        item {
            Segments(listOf("Сегодня", "7 дней", period), range) { choice ->
                client.openedPeriod = null
                client.trafficRange = choice
            }
        }
        if (range == 2 && billing != null && budgets.size > 1)
            item {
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
        if (report?.failed == true)
            item { Notice("Не удалось прочитать историю. Проверьте доступ к хранилищу.", Rose) }
        item {
            val large = LocalDensity.current.fontScale > 1.2f
            FlowRow(
                Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
                maxItemsInEachRow = if (large) 1 else 3,
            ) {
                sections.forEach { (key, name) ->
                    val color = trafficAccent(key)
                    Surface(
                        onClick = {
                            client.trafficDirection = key
                            client.trafficProfile = null
                        },
                        modifier = Modifier.weight(1f),
                        shape = RoundedCornerShape(14.dp),
                        color = Panel,
                        border = BorderStroke(1.dp, if (direction == key) color else Line),
                    ) {
                        Column(
                            Modifier.padding(10.dp),
                            verticalArrangement = Arrangement.spacedBy(5.dp),
                        ) {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(4.dp),
                            ) {
                                Box(Modifier.size(8.dp).background(color, RoundedCornerShape(2.dp)))
                                Caption(name, tone = color, size = 12)
                            }
                            Title(
                                rows[key]?.let { TrafficDates.format(it.sumOf { r -> r.total }) }
                                    ?: "—",
                                size = 16,
                            )
                        }
                    }
                }
            }
        }
        if (ids.size > 1)
            item {
                Picker("Подключение", profile?.let(::label) ?: "Все подключения") {
                    client.launch {
                        val choices = listOf("" to "Все подключения") + ids.map { it to label(it) }
                        client.sheets.choose("Подключение", choices, profile.orEmpty())?.let {
                            client.trafficProfile = it.ifBlank { null }
                        }
                    }
                }
            }
        if (report == null) item { LinearProgressIndicator(Modifier.fillMaxWidth()) }
        else if (filtered.isEmpty()) item { Caption("Нет данных за выбранный период.") }
        else
            item {
                val points = remember(days, profile, direction) { days.daily(direction, profile) }
                TrafficChart(title, points, trafficAccent(direction), "$direction/$profile/$range")
            }
        if (client.pending) item { PendingChanges(client) }
        val proxies =
            client.data.connections
                .filter { it.server.isProxy }
                .sortedByDescending { it.id == profile }
        if (proxies.isEmpty()) item { Caption("Добавьте HTTP/HTTPS-профиль для настройки пакета.") }
        items(proxies, key = { "budget/" + it.id }) { proxy ->
            val limit = budgets.find { it.profile == proxy.id }
            val saved = client.data.limits.find { it.profile == proxy.id }
            val caption =
                when {
                    limit == null -> "Предупреждение и остановка"
                    proxy.id in client.status.unavailable -> "Приостановлено · архив недоступен"
                    else -> report?.budgets?.get(proxy.id)?.summary(limit) ?: "Нет данных"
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
        if (filtered.isNotEmpty()) {
            val breakdown = client.trafficBreakdown
            item {
                Segments(listOf("Группы", "Сервисы", "Приложения"), breakdown) {
                    client.trafficBreakdown = it
                }
            }
            val groups =
                if (breakdown == 0) applied.trafficGroups(filtered)
                else {
                    fun key(row: TrafficRow) =
                        if (breakdown == 1) row.key.service
                        else row.key.app?.let { client.installed[it] ?: it }
                    if (filtered.none { key(it) != null }) emptyList()
                    else filtered.groupBy { key(it) ?: "Без разбивки" }.toList()
                }
            if (groups.isEmpty()) item { Caption("Нет данных для разбивки.") }
            items(groups.sortedByDescending { it.second.sumOf { row -> row.total } }) {
                (name, records) ->
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Title(name, size = 14)
                        Caption("↓ " + TrafficDates.format(records.sumOf { it.down }), size = 12)
                    }
                    Column(horizontalAlignment = Alignment.End) {
                        Title(TrafficDates.format(records.sumOf { it.total }), size = 14)
                        Caption("↑ " + TrafficDates.format(records.sumOf { it.up }), size = 12)
                    }
                }
                DividerLine()
            }
        }
        items(client.data.subscriptions) { source ->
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
        item {
            Caption(
                "Оценка на этом устройстве. Строки разных разбивок описывают один и тот же объём. Служебные запросы учитываются при наличии данных. Трафик вне VPN не учтён.",
                size = 12,
            )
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
