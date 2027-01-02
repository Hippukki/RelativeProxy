// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.os.SystemClock
import android.text.format.DateUtils
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import java.time.LocalDate
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext

/**
 * Дневные суммы и пакеты берутся из единого среза архива.
 *
 * @property revision Версия настроек, для которой прочитаны лимиты.
 * @property today Местная дата чтения.
 * @property overall Суммы за день и история профилей.
 * @property totals Остатки и признаки доступности для выбранных лимитов.
 */
internal data class HomeUsage(
    val revision: String,
    val today: LocalDate,
    val overall: TrafficOverview,
    val totals: List<TrafficSeed>,
)

/** Показать карту, действующие выходы и расход. Скрыть старый план при смене ревизии. */
@Composable
internal fun HomeScreen(client: Client, globe: GlobeLayer?) {
    val data = client.applied
    val plan = client.plan
    if (plan == null || plan.settings.revision != data.revision) {
        Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
            CircularProgressIndicator()
        }
        return
    }
    val status = client.status
    val servers = remember(data.revision) { data.connections.associateBy { it.id } }
    val limits = remember(data.revision) { data.limits.filter { it.profile in servers } }
    val groups =
        remember(plan, status) {
            val directShown =
                plan.groups.any { it.id != ExitRoute.DEFAULT && it.target == "direct" }
            plan.groups
                .filterNot { group ->
                    group.id == ExitRoute.DEFAULT &&
                        directShown &&
                        group.target == "direct" &&
                        !liveLabel(plan, group, status).failed &&
                        (!status.running || status.selections[group.id] == ExitRoute.DIRECT)
                }
                .sortedBy { it.id == ExitRoute.DEFAULT }
        }
    var expanded by rememberSaveable { mutableStateOf(false) }
    val cached by
        whileVisible(client.homeUsage, data.revision, status.running, client.refreshTraffic) {
            while (true) {
                value =
                    withContext(Dispatchers.IO) {
                        val today = LocalDate.now()
                        val summary = TrafficOverview(today)
                        HomeUsage(
                            data.revision,
                            today,
                            summary,
                            Vault.traffic(client.context).seed(limits, today, summary),
                        )
                    }
                client.homeUsage = value
                delay(if (status.running) 1500L else 30000L)
            }
        }
    val usage = cached?.takeIf { it.revision == data.revision && it.today == LocalDate.now() }
    val packages =
        remember(usage, limits, status.capped, status.unavailable) {
            val seeds = usage?.totals?.associateBy { it.profile }.orEmpty()
            limits.mapNotNull { limit -> seeds[limit.profile]?.let { limit to it } }
                .sortedBy { (limit, seed) ->
                    when {
                        seed.profile in status.capped || seed.profile in status.unavailable ||
                            seed.unavailable || seed.used >= limit.bytes -> 0
                        seed.used * 100.0 >= limit.warn * limit.bytes.toDouble() -> 1
                        else -> 2
                    }
                }
        }
    val list = rememberLazyListState()
    val docked by remember { derivedStateOf { list.firstVisibleItemIndex > 0 } }
    Column(Modifier.fillMaxSize()) {
        LazyColumn(
            state = list,
            modifier = Modifier.weight(1f),
            contentPadding = PaddingValues(17.dp, 3.dp, 17.dp, 16.dp),
        ) {
            item { Hero(client, plan, status, globe) }
            if (client.pending) block { PendingChanges(client) }
            else
                client.catalogNotice?.let { message ->
                    block {
                        Notice(message, Sky, "Сравнить") {
                            client.launch { client.compareRelease(catalogs.directory) }
                        }
                    }
                }
            if (status.detail.isNotEmpty() && (!status.running || status.detail.length > 82))
                block { Notice(status.detail, Rose) }
            if (data.connections.isEmpty() && data.groups.isEmpty() && !status.running) {
                block {
                    Heading("Первое подключение")
                    Spacer(Modifier.height(8.dp))
                    CardGroup {
                        Entry(
                            "Добавить подписку или прокси",
                            "Ссылка HTTPS или ручная настройка",
                            R.drawable.ic_plus,
                        ) {
                            client.launch { client.addConnection() }
                        }
                        DividerLine()
                        Entry(
                            "Сканировать QR с ПК",
                            "Устройства должны быть в одной частной сети",
                            R.drawable.ic_qr,
                            Sky,
                        ) {
                            client.system(DeviceAction.Scan)
                        }
                    }
                }
            } else {
                if (usage != null) {
                    val visible = if (expanded) packages else packages.take(1)
                    visible.forEach { (limit, seed) ->
                        val record = servers.getValue(limit.profile)
                        block(key = "limit-" + record.id) {
                            BudgetPanel(record.name, limit, seed, usage.overall.days(record.id), status) {
                                client.openPackage(TrafficPeriod(limit, usage.today, data.revision))
                            }
                        }
                    }
                    if (packages.size > 1)
                        item(key = "other-limits") {
                            Action(
                                if (expanded) "Свернуть пакеты" else "Ещё пакеты · ${packages.size - 1}",
                                Modifier.fillMaxWidth(),
                                flat = true,
                            ) { expanded = !expanded }
                        }
                }
                block {
                    Heading("Маршруты") {
                        Action("Настроить", icon = R.drawable.ic_arrow, flat = true) {
                            client.go(Section.Routes)
                        }
                    }
                    Spacer(Modifier.height(5.dp))
                }
                routeRows(groups) { group ->
                    client.HomeRoute(group, liveLabel(plan, group, status), status.running)
                }
            }
            block {
                CardGroup {
                    if (data.excludedApps.isNotEmpty()) {
                        Entry(
                            if (status.lockdown == true) "Проверьте системную блокировку"
                            else "Приложения вне VPN · " + data.excludedApps.size,
                            status.exclusionNotice(),
                            R.drawable.ic_shield,
                            Amber,
                        ) {
                            client.launch { client.editExclusions() }
                        }
                        DividerLine()
                    }
                    Entry("Журнал подключений", "События сети и экспорт", R.drawable.ic_doc) {
                        client.system(DeviceAction.Journal)
                    }
                }
            }
            if (status.inactiveExclusions.isNotEmpty())
                block {
                    Notice(
                        "Не найдены при запуске · " +
                            status.inactiveExclusions.joinToString() +
                            ". После установки переподключите VPN.",
                        Amber,
                    )
                }
        }
        AnimatedVisibility(docked) {
            Box(
                Modifier.fillMaxWidth().background(Rail).padding(5.dp),
                contentAlignment = Alignment.Center,
            ) {
                ConnectButton(client)
            }
        }
    }
}

/** Вертикальный интервал отделяет секции, внутри карточки строки соприкасаются. */
internal fun LazyListScope.block(key: String? = null, content: @Composable ColumnScope.() -> Unit) {
    item(key = key) { Column(Modifier.fillMaxWidth().padding(top = 12.dp), content = content) }
}

/** Ленивая отрисовка строк общей карточки с непрерывной границей. */
internal fun LazyListScope.routeRows(
    groups: List<RouteGroup>,
    content: @Composable (RouteGroup) -> Unit,
) {
    itemsIndexed(
        groups,
        key = { _, group -> "route/" + group.id },
        contentType = { _, _ -> "route" },
    ) { index, group ->
        val top = if (index == 0) 16.dp else 0.dp
        val bottom = if (index == groups.lastIndex) 16.dp else 0.dp
        val shape = RoundedCornerShape(top, top, bottom, bottom)
        Box(
            Modifier.fillMaxWidth()
                .clip(shape)
                .background(Line)
                .padding(
                    start = 1.dp,
                    end = 1.dp,
                    top = if (index == 0) 1.dp else 0.dp,
                    bottom = 1.dp,
                )
                .clip(shape)
                .background(Panel)
        ) {
            content(group)
        }
    }
}

/** Показать состояние общего маршрута и действие подключения. */
@Composable
private fun Hero(client: Client, plan: SessionPlan, status: Status, globe: GlobeLayer?) {
    val warning = status.detail.isNotEmpty()
    val background =
        when {
            warning -> listOf(Color(0xFF30272B), Color(0xFF283342))
            status.running -> listOf(Color(0xFF182B3C), Color(0xFF123442), Color(0xFF0A4B4C))
            else -> listOf(Color(0xFF182539), Color(0xFF213348))
        }
    val shape = RoundedCornerShape(19.dp)
    val spacious = LocalDensity.current.fontScale <= 1.18f
    Box(
        Modifier.fillMaxWidth()
            .heightIn(min = 174.dp)
            .clip(shape)
            .background(Brush.linearGradient(background))
            .border(1.dp, if (status.running) Color(0xFF24515C) else Outline, shape)
    ) {
        if (globe != null)
            Box(Modifier.matchParentSize(), contentAlignment = Alignment.BottomEnd) {
                Orbit(
                    globe,
                    plan,
                    status,
                    client.sheets.current == null,
                    Modifier.fillMaxWidth(if (spacious) .56f else .38f)
                        .fillMaxHeight(if (spacious) .69f else .39f),
                )
            }
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            SessionTime(status)
            Title(status.title, size = if (status.title.length <= 17) 25 else 20)
            val summary = homeSummary(plan, status)
            val selected =
                status.decisions.filterValues { it.selected == ExitRoute.BLOCK }.keys.singleOrNull()
            Row(
                Modifier.fillMaxWidth(if (spacious) .56f else 1f).clickable {
                    val key = if (warning) selected else ExitRoute.DEFAULT
                    if (key in plan.groupsById)
                        client.launch { client.routeInfo(checkNotNull(key)) }
                    else client.go(Section.Routes)
                },
                verticalAlignment = Alignment.Bottom,
            ) {
                Column(Modifier.weight(1f, fill = false)) {
                    Caption(summary.substringBefore('\n'), tone = if (warning) Amber else Soft)
                    if ('\n' in summary)
                        Title(summary.substringAfter('\n'), size = 14, color = Color(0xFFC5F8EE))
                }
                Symbol(R.drawable.ic_chev, Soft, 14)
            }
            Spacer(Modifier.height(1.dp))
            ConnectButton(client)
        }
    }
}

/** Отсчитывать время от старта службы монотонными часами Android. */
@Composable
private fun SessionTime(status: Status) {
    val color = if (status.detail.isNotEmpty()) Amber else if (status.running) Mint else Soft
    val reading by
        whileVisible("", status.running) {
            if (status.running)
                while (true) {
                    val elapsed =
                        (SystemClock.elapsedRealtime() - Tunnel.startedAt).coerceAtLeast(0) / 1000
                    val meter = Tunnel.meter
                    value =
                        if (Tunnel.startedAt == 0L) ""
                        else
                            " /   " +
                                DateUtils.formatElapsedTime(elapsed) +
                                (meter?.let {
                                    "    ↓ " +
                                        TrafficDates.format(it.down) +
                                        "   ↑ " +
                                        TrafficDates.format(it.up)
                                } ?: "")
                    delay(1000)
                }
            else value = ""
        }
    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(7.dp),
    ) {
        Box(Modifier.size(9.dp).background(color, CircleShape))
        Title("VPN", size = 11, color = color)
        if (reading.isNotBlank()) Caption(reading, tone = Fore, size = 11)
    }
}

/** Подписать общий маршрут только после подтверждения ядром. */
private fun homeSummary(plan: SessionPlan, status: Status): String {
    if (!status.running) return "Обычная сеть устройства"
    val stopped = status.decisions.values.singleOrNull { it.selected == ExitRoute.BLOCK }
    if (stopped?.accountingUnavailable == true) return "Учёт недоступен · проверьте хранилище"
    if (stopped?.limitedProfile != null) return plan.settings.stopReason(stopped)
    if (status.detail.isNotEmpty())
        return if (status.detail.length <= 82) status.detail else "Проверьте состояние маршрутов"
    val output = status.selections[ExitRoute.DEFAULT] ?: return "Ожидаем проверку выходов"
    val name = plan.settings.connections.find { it.id == output }?.name ?: plan.describe(output)
    val title = "Остальной трафик"
    return "$title\n$name"
}

/**
 * Использовать страну именно выбранного выхода. При неудачной проверке удалить прежние значения.
 */
private fun liveLabel(plan: SessionPlan, group: RouteGroup, status: Status): RouteLabel {
    val settings = plan.settings
    if (group.paused) return interrupted("Выберите замену")
    if (!status.running) {
        val intended = settings.ruleLabel(group)
        val profile = settings.planned(group) ?: return intended
        val country = Status(countryCode = profile.country).country ?: intended.title
        return intended.copy(title = country, detail = profile.shortName())
    }
    val decision =
        status.decisionFor(settings, group.id)
            ?: return RouteLabel("Проверка…", "Ожидаем выход", Sky)
    val output = decision.selected
    if (output == ExitRoute.BLOCK) {
        return when {
            decision.accountingUnavailable -> interrupted("Архив недоступен", true)
            decision.limitedProfile != null -> interrupted("Лимит исчерпан", true)
            else -> interrupted(decision.reason)
        }
    }

    val measurement = status.checks[output]
    if (measurement?.available == false)
        return RouteLabel("Нет ответа", "Проверьте сеть", Amber, failed = true)
    if (output == ExitRoute.DIRECT) return directLabel(group, measurement?.milliseconds)
    val profile = settings.connections.find { it.id == output } ?: return interrupted("Нет профиля")
    return measuredLabel(profile, measurement)
}

/** Уточнить, запланирован ли прямой выход или выбран после сбоя. */
private fun directLabel(group: RouteGroup, delay: Int?): RouteLabel {
    val detail =
        when {
            group.alwaysDirect -> "Всегда напрямую"
            group.target == "direct" -> "Обычная сеть"
            else -> "Прямой резерв"
        }
    return RouteLabel("Напрямую", detail, Mint, latency = delay)
}

/** Подписать проверенный профиль и не показывать устаревшую страну, пока идёт измерение. */
private fun measuredLabel(
    profile: ConnectionRecord,
    measurement: ExitReading?,
): RouteLabel {
    val proxy = profile.server.isProxy
    val country =
        if (measurement == null) "Проверка…"
        else
            Status(countryCode = measurement.country).let { location ->
                if (location.country == null) "Страна неизвестна" else location.countryWithFlag
            }
    return RouteLabel(
        country,
        profile.shortName(),
        if (proxy) Amber else Sky,
        latency = measurement?.milliseconds,
    )
}

/** Две строки на маршрут. Расход и состав доступны при открытии группы. */
@Composable
private fun Client.HomeRoute(group: RouteGroup, output: RouteLabel, running: Boolean) {
    val stacked = LocalDensity.current.fontScale > 1.22f
    Row(
        Modifier.fillMaxWidth().clickable { launch { routeInfo(group.id) } }
            .padding(horizontal = 12.dp, vertical = 10.dp),
        horizontalArrangement = Arrangement.spacedBy(9.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        GroupBadge(remember(group) { groupStyles.resolve(group) })
        Column(Modifier.weight(1f)) {
            Text(
                group.name,
                fontSize = 14.sp,
                lineHeight = 19.sp,
                fontWeight = FontWeight.Bold,
                maxLines = if (stacked) 3 else 1,
                overflow = TextOverflow.Ellipsis,
            )
            Caption(
                output.detail,
                size = 12,
                tone = if (output.failed) output.accent else Soft,
                lines = if (output.failed || stacked) 3 else 1,
            )
            if (stacked) ExitSummary(output, running)
        }
        if (!stacked)
            Column(Modifier.weight(.85f), horizontalAlignment = Alignment.End) {
                ExitSummary(output, running)
            }
        Symbol(R.drawable.ic_chev, Hint, 13)
    }
}

/** До запуска страна относится к сохранённому правилу, после запуска — к измерению. */
@Composable
private fun ExitSummary(output: RouteLabel, running: Boolean) {
    Text(
        output.title,
        color = output.accent,
        fontWeight = FontWeight.Bold,
        fontSize = 13.sp,
        lineHeight = 18.sp,
        maxLines = 2,
        overflow = TextOverflow.Ellipsis,
    )
    if (!running && !output.failed) Caption("Прогноз", size = 11)
    else output.latency?.let { DelayLabel(it) }
}

/** В карточке вне обзора достаточно суточного среза, без чтения расчётных периодов. */
@Composable
internal fun TodayForGroup(client: Client, groupId: String) {
    val revision = client.applied.revision
    val summary =
        if (client.page == Section.Home)
            client.homeUsage?.takeIf { it.revision == revision && it.today == LocalDate.now() }?.overall
        else {
            val reading by whileVisible<TrafficOverview?>(null, revision, client.status.running) {
                while (true) {
                    value = withContext(Dispatchers.IO) {
                        val today = LocalDate.now()
                        TrafficOverview(today).also {
                            Vault.traffic(client.context).seed(emptyList(), today, it)
                        }
                    }
                    delay(if (client.status.running) 3000L else 30000L)
                }
            }
            reading
        }
    val volume = summary?.total(groupId)
    Property("Сегодня", when {
        summary == null -> "Загружаем…"
        volume == null -> "Нет измерений"
        else -> TrafficDates.format(volume)
    })
}

/** Общая строка обзора и редактора. При крупном шрифте колонки располагаются друг под другом. */
@Composable
internal fun Client.RouteLine(
    group: RouteGroup,
    detail: String,
    output: RouteLabel,
    usage: String? = null,
    more: (() -> Unit)? = null,
    click: () -> Unit,
) {
    val wideText = LocalDensity.current.fontScale > 1.22f
    val left: @Composable () -> Unit = {
        Text(
            group.name,
            fontSize = 14.sp,
            lineHeight = 18.sp,
            fontWeight = FontWeight.Bold,
            maxLines = if (wideText) 4 else 2,
            overflow = TextOverflow.Ellipsis,
        )
        Caption(detail, size = 12, lines = if (wideText) 4 else 2)
        if (!usage.isNullOrEmpty()) Caption(usage, size = 11, lines = 2)
    }
    val right: @Composable () -> Unit = {
        Text(
            output.title,
            color = output.accent,
            fontWeight = FontWeight.Bold,
            fontSize = 14.sp,
            lineHeight = 18.sp,
            maxLines = 2,
            overflow = TextOverflow.Ellipsis,
        )
        Caption(output.detail, size = 12, lines = if (wideText) 4 else 2)
        output.latency?.let { DelayLabel(it) }
    }
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Row(
            Modifier.weight(1f)
                .clickable(onClick = click)
                .padding(
                    start = 12.dp,
                    top = 10.dp,
                    end = if (more == null) 9.dp else 0.dp,
                    bottom = 10.dp,
                ),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(9.dp),
        ) {
            GroupBadge(remember(group) { groupStyles.resolve(group) })
            if (wideText)
                Column(Modifier.weight(1f)) {
                    left()
                    Spacer(Modifier.height(5.dp))
                    right()
                }
            else {
                Column(Modifier.weight(1f)) { left() }
                Column(Modifier.weight(1.16f), horizontalAlignment = Alignment.End) { right() }
            }
            if (more == null) Symbol(R.drawable.ic_chev, Hint, 13)
        }
        if (more != null) IconAction(R.drawable.ic_dots, "Действия · " + group.name, action = more)
    }
}

/** Подписать измеренную задержку выхода в миллисекундах. */
@Composable
internal fun DelayLabel(milliseconds: Int) {
    Row(
        horizontalArrangement = Arrangement.spacedBy(4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Symbol(R.drawable.ic_signal, Mint, 13)
        Caption("$milliseconds мс", tone = Mint, size = 11)
    }
}
