// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.focusable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.key.*
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import java.time.format.DateTimeFormatter
import java.util.Locale

/** Выбор столбца меняет одновременно дату, сумму и обе стороны передачи. */
@Composable
internal fun TrafficChart(title: String, points: List<DayUsage>, accent: Color, filter: String) {
    var selected by
        rememberSaveable(filter, points.firstOrNull()?.date?.toString(), points.size) {
            mutableIntStateOf(-1)
        }
    val selectedDay = points.getOrNull(selected)
    val reading = remember(points, selected) {
        if (selectedDay == null) points.totals() else selectedDay.amount
    }
    val current = remember(reading) { TrafficDates.format(reading?.total) }
    val label = selectedDay?.label() ?: title
    CardGroup {
        Column(
            Modifier.fillMaxWidth().padding(13.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                Text(
                    label,
                    Modifier.weight(1f),
                    fontSize = 14.sp,
                    lineHeight = 18.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
                Title(
                    current,
                    Modifier.widthIn(max = 150.dp).semantics { liveRegion = LiveRegionMode.Polite },
                    14,
                    accent,
                )
            }
            if (points.size == 1) {
                val ratio =
                    if (reading == null || reading.total == 0L) 0f
                    else reading.down.toFloat() / reading.total
                LinearProgressIndicator(
                    progress = { ratio },
                    modifier = Modifier.fillMaxWidth().height(9.dp).clip(RoundedCornerShape(6.dp)),
                    color = accent,
                    trackColor = accent.copy(alpha = .3f),
                    gapSize = 0.dp,
                    drawStopIndicator = {},
                )
            } else if (points.isNotEmpty()) {
                val maximum = maxOf(1L, points.maxOf { it.amount?.total ?: 0L })
                val growth = remember(filter, points.size) { Animatable(0f) }
                LaunchedEffect(growth) { growth.animateTo(1f, tween(240)) }
                val choose: (Int) -> Unit = { i -> selected = if (selected == i) -1 else i }
                Canvas(
                    Modifier.fillMaxWidth()
                        .height(104.dp)
                        .semantics {
                            contentDescription = "Расход по дням. $label · $current"
                            onClick("Следующий день") {
                                selected = if (selected == points.lastIndex) -1 else selected + 1
                                true
                            }
                            customActions =
                                listOf(
                                    CustomAccessibilityAction("За период") {
                                        selected = -1
                                        true
                                    }
                                )
                        }
                        .onKeyEvent { e ->
                            if (e.type != KeyEventType.KeyDown) false
                            else
                                when (e.key) {
                                    Key.DirectionLeft -> {
                                        selected =
                                            if (selected < 0) points.lastIndex else selected - 1
                                        true
                                    }
                                    Key.DirectionRight -> {
                                        selected =
                                            if (selected == points.lastIndex) -1 else selected + 1
                                        true
                                    }
                                    Key.Escape -> {
                                        selected = -1
                                        true
                                    }
                                    else -> false
                                }
                        }
                        .focusable()
                        .pointerInput(filter, points.first().date, points.size) {
                            detectTapGestures { point ->
                                choose(
                                    (point.x * points.size / size.width)
                                        .toInt()
                                        .coerceIn(0, points.lastIndex)
                                )
                            }
                        }
                ) {
                    val step = size.width / points.size
                    val width = minOf(step * .71f, 35.dp.toPx())
                    repeat(5) {
                        val y = it * size.height / 4
                        drawLine(Line, Offset(0f, y), Offset(size.width, y), 1.dp.toPx())
                    }
                    points.forEachIndexed { index, day ->
                        val x = step * (index + .5f)
                        val value = day.amount?.total
                        val color =
                            when {
                                index == selected -> accent
                                selected >= 0 -> accent.copy(alpha = .34f)
                                else -> accent.copy(alpha = .74f)
                            }
                        if (value == null)
                            drawCircle(
                                if (index == selected) accent else Hint,
                                1.5.dp.toPx(),
                                Offset(x, size.height - 2.dp.toPx()),
                            )
                        else {
                            val height =
                                maxOf(
                                    1.dp.toPx(),
                                    value.toFloat() / maximum * size.height * growth.value,
                                )
                            drawRoundRect(
                                color,
                                Offset(x - width / 2, size.height - height),
                                Size(width, height),
                                CornerRadius(minOf(width / 3, 4.dp.toPx())),
                            )
                        }
                    }
                }
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                    listOf(0, points.lastIndex / 2, points.lastIndex).distinct().forEach { i ->
                        Caption(points[i].label(), size = 11)
                    }
                }
            }
            FlowRow(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Title("↓ " + (reading?.let { TrafficDates.format(it.down) } ?: "—"), size = 13)
                Caption(
                    if (reading == null) "Нет данных"
                    else if (points.size == 1) "Сегодня"
                    else if (selectedDay == null) "За период" else "За день",
                    size = 11,
                )
                Title("↑ " + (reading?.let { TrafficDates.format(it.up) } ?: "—"), size = 13)
            }
        }
    }
}

/** Локализовать день и месяц для подписи оси и выбранного столбца. */
private fun DayUsage.label() = date.format(dayLabel).trimEnd('.')

private val dayLabel = DateTimeFormatter.ofPattern("d MMM", Locale.forLanguageTag("ru-RU"))
