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
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.semantics.*
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.compose.ui.window.SecureFlagPolicy
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Одни и те же суммы для краткой сводки и результата поиска. */
@Composable
internal fun TrafficItemRow(item: TrafficItem, accent: Color) {
    val amount = item.amount
    Column(
        Modifier.fillMaxWidth().semantics(mergeDescendants = true) {}.padding(13.dp, 10.dp),
        verticalArrangement = Arrangement.spacedBy(4.dp),
    ) {
        FlowRow(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Title(item.title, Modifier.padding(end = 8.dp), 14)
            Title(remember(amount) { TrafficDates.format(amount.total) }, size = 14)
        }
        FlowRow(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Caption(
                remember(amount) {
                    "↓ " + TrafficDates.format(amount.down) +
                        "     ↑ " + TrafficDates.format(amount.up)
                },
                Modifier.padding(end = 8.dp),
                size = 12,
            )
            Caption(remember(item.share) { item.percentage() }, tone = accent, size = 12)
        }
        Box(
            Modifier.fillMaxWidth().height(4.dp).clip(RoundedCornerShape(2.dp)).background(Outline)
        ) {
            Box(Modifier.fillMaxWidth(item.share.toFloat()).fillMaxHeight().background(accent))
        }
    }
}

/** Меню с полной подписью каждого варианта и явным обозначением текущего порядка. */
@Composable
private fun TrafficSort(order: TrafficOrder, compact: Boolean, select: (TrafficOrder) -> Unit) {
    var expanded by remember { mutableStateOf(false) }
    val focus = LocalFocusManager.current
    Box {
        Surface(
            onClick = {
                focus.clearFocus()
                expanded = true
            },
            modifier =
                Modifier.heightIn(min = 46.dp).semantics {
                    contentDescription = "Сортировка. " + order.label
                },
            shape = RoundedCornerShape(12.dp),
            color = Raised,
            border = BorderStroke(1.dp, Outline),
        ) {
            Row(
                Modifier.padding(11.dp, 8.dp),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (compact) {
                    Title(
                        when (order) {
                            TrafficOrder.MOST -> "↓"
                            TrafficOrder.LEAST -> "↑"
                            TrafficOrder.NAME -> "АЯ"
                        },
                        size = 14,
                    )
                } else Title(order.short, size = 13)
                Box(Modifier.rotate(if (expanded) -90f else 90f)) {
                    Symbol(R.drawable.ic_chev, Soft, 15)
                }
            }
        }
        DropdownMenu(
            expanded = expanded,
            onDismissRequest = { expanded = false },
            shape = Corners,
            containerColor = Raised,
            border = BorderStroke(1.dp, Outline),
            tonalElevation = 0.dp,
            shadowElevation = 8.dp,
        ) {
            TrafficOrder.entries.forEach { option ->
                val active = option == order
                DropdownMenuItem(
                    text = { Caption(option.label, tone = if (active) Mint else Fore, size = 14) },
                    onClick = {
                        expanded = false
                        if (!active) select(option)
                    },
                    modifier =
                        Modifier.padding(horizontal = 7.dp)
                            .clip(RoundedCornerShape(10.dp))
                            .background(if (active) Selected else Color.Transparent)
                            .semantics { selected = active },
                    trailingIcon = {
                        if (active) Symbol(R.drawable.ic_check, Mint, 18)
                        else Spacer(Modifier.size(18.dp))
                    },
                    contentPadding = PaddingValues(horizontal = 11.dp, vertical = 7.dp),
                )
            }
        }
    }
}

/**
 * Сумма, счётчик и строки обновляются одновременно, даже пока в фоне идёт новый поиск.
 *
 * @property total Объём периода в байтах до поиска.
 * @property count Число записей до поиска.
 * @property rows Найденные строки в выбранном порядке.
 */
private class TrafficResults(val total: Long, val count: Int, val rows: List<TrafficItem>)

/** Полный список сохраняет позицию при обновлении расхода и сбрасывает её только по команде. */
@Composable
internal fun TrafficDetails(
    title: String,
    period: String,
    total: Long,
    data: TrafficBreakdown,
    accent: Color,
    focusSearch: Boolean,
    close: () -> Unit,
) {
    var query by rememberSaveable { mutableStateOf("") }
    var order by rememberSaveable { mutableStateOf(TrafficOrder.MOST) }
    val list = rememberLazyListState()
    var reset by rememberSaveable { mutableStateOf(false) }
    var results by remember { mutableStateOf<TrafficResults?>(null) }
    LaunchedEffect(data, total, query, order) {
        val text = query
        val sort = order
        val rows =
            if (text.isBlank() && sort == TrafficOrder.MOST) data.rows
            else withContext(Dispatchers.Default) { data.matches(text, sort) }
        results = TrafficResults(total, data.rows.size, rows)
        if (reset) {
            list.requestScrollToItem(0)
            reset = false
        }
    }
    Dialog(
        onDismissRequest = close,
        properties =
            DialogProperties(
                usePlatformDefaultWidth = false,
                decorFitsSystemWindows = false,
                securePolicy = SecureFlagPolicy.SecureOn,
            ),
    ) {
        Box(
            Modifier.fillMaxSize().background(Ink).safeDrawingPadding(),
            contentAlignment = Alignment.TopCenter,
        ) {
            BoxWithConstraints(
                Modifier.widthIn(max = 640.dp).fillMaxSize().padding(horizontal = 15.dp)
            ) {
                val scale = LocalDensity.current.fontScale
                val short = maxHeight < 360.dp * scale
                val tight = maxHeight < 185.dp * scale
                val compact = maxWidth < 320.dp * scale
                val requester = remember { FocusRequester() }
                LaunchedEffect(Unit) { if (focusSearch) requester.requestFocus() }
                Column(
                    Modifier.fillMaxSize().semantics { paneTitle = title },
                    verticalArrangement = Arrangement.spacedBy(if (short) 4.dp else 9.dp),
                ) {
                    if (!tight)
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Title(title, Modifier.weight(1f))
                            IconAction(R.drawable.ic_close, "Закрыть список", action = close)
                        }
                    val result = results
                    val bytes = result?.total ?: total
                    val amount = remember(bytes) { TrafficDates.format(bytes) }
                    if (!short) {
                        FlowRow(
                            Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Caption(period, Modifier.padding(end = 8.dp), tone = accent, lines = 2)
                            Title(amount, size = 14)
                        }
                    }
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Box(Modifier.weight(1f).focusRequester(requester)) {
                            SearchInput(query, "Поиск") { next ->
                                if (query != next) {
                                    query = next
                                    reset = true
                                }
                            }
                        }
                        TrafficSort(order, compact || tight) {
                            order = it
                            reset = true
                        }
                        if (tight)
                            IconAction(R.drawable.ic_close, "Закрыть список", action = close)
                    }
                    if (result == null) {
                        LinearProgressIndicator(Modifier.fillMaxWidth())
                    } else {
                        val rows = result.rows
                        Caption(
                            "Найдено ${rows.size} из ${result.count}" +
                                if (short) " · $amount" else "",
                            Modifier.semantics { liveRegion = LiveRegionMode.Polite },
                            size = 12,
                            lines = 1,
                        )
                        LazyColumn(
                            Modifier.fillMaxWidth().weight(1f),
                            state = list,
                            contentPadding = PaddingValues(bottom = 12.dp),
                            verticalArrangement = Arrangement.spacedBy(7.dp),
                        ) {
                            if (rows.isEmpty()) {
                                item {
                                    CardGroup {
                                        Caption(
                                            if (result.count == 0) "Нет данных для разбивки."
                                            else "Ничего не найдено. Измените запрос.",
                                            Modifier.padding(13.dp),
                                        )
                                        if (query.isNotEmpty())
                                            Action(
                                                "Сбросить поиск",
                                                Modifier.fillMaxWidth(),
                                                flat = true,
                                            ) {
                                                query = ""
                                                reset = true
                                            }
                                    }
                                }
                            }
                            items(rows, key = { it.key }) { row ->
                                CardGroup { TrafficItemRow(row, accent) }
                            }
                        }
                    }
                    if (!short)
                        Caption(
                            "Доля от расхода за весь период. Поиск меняет только список.",
                            Modifier.padding(bottom = 12.dp),
                            size = 12,
                        )
                }
            }
        }
    }
}
