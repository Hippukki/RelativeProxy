// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import java.time.format.DateTimeFormatter

/** Запись с пропущенными сутками не превращается в нулевой расход. */
@Composable
internal fun BudgetPanel(
    name: String,
    limit: TrafficLimit,
    seed: TrafficSeed,
    days: List<Long?>,
    status: Status,
    action: () -> Unit,
) {
    val unavailable = seed.unavailable || seed.profile in status.unavailable
    val known = !unavailable && days.isNotEmpty()
    val exceeded = known && seed.used >= limit.bytes
    val warning = known && seed.used * 100.0 >= limit.warn * limit.bytes.toDouble()
    val closed = seed.profile in status.capped || limit.stop && (unavailable || exceeded)
    val color = if (exceeded || closed) Rose else Amber
    val volume = TrafficDates.format(limit.bytes)
    val amount = if (known) TrafficDates.format(seed.used) + " из " + volume else "Пакет " + volume
    val message =
        when {
            unavailable && closed -> "Приостановлено · архив недоступен"
            unavailable -> "Расход неизвестен"
            closed -> "Профиль приостановлен"
            !known -> "Нет измерений"
            exceeded -> "Лимит исчерпан"
            warning ->
                "Порог ${limit.warn}% · осталось " + TrafficDates.format(limit.bytes - seed.used)
            else -> "Осталось " + TrafficDates.format(limit.bytes - seed.used)
        }
    val start = seed.period.format(DateTimeFormatter.ofPattern("dd.MM"))
    val fraction by
        animateFloatAsState(
            (seed.used.toFloat() / limit.bytes).coerceIn(0f, 1f),
            label = "Расход пакета",
        )
    Surface(onClick = action, shape = Corners, border = BorderStroke(1.dp, Line), color = Panel) {
        Column(
            Modifier.fillMaxWidth().padding(13.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(7.dp),
            ) {
                Symbol(R.drawable.ic_stats, color, 16)
                Text(
                    name,
                    Modifier.weight(1f),
                    fontSize = 14.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
                Title(amount, Modifier.widthIn(max = 170.dp), 13)
            }
            if (known)
                LinearProgressIndicator(
                    progress = { fraction },
                    modifier = Modifier.fillMaxWidth().height(5.dp).clip(RoundedCornerShape(4.dp)),
                    color = color,
                    trackColor = Outline,
                    gapSize = 0.dp,
                    drawStopIndicator = {},
                )
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(7.dp),
            ) {
                Caption(
                    "$message · с $start",
                    Modifier.weight(1f),
                    if (closed || warning || unavailable) color else Soft,
                    12,
                )
                if (known && days.count { it != null } > 1) Sparkline(days, color)
                Symbol(R.drawable.ic_chev, Hint, 14)
            }
        }
    }
}

/** Кривая рисуется на плотности текущего экрана. На пробелах в архиве линия прерывается. */
@Composable
private fun Sparkline(values: List<Long?>, color: Color) {
    Canvas(Modifier.size(85.dp, 26.dp)) {
        val maximum = maxOf(1L, values.filterNotNull().maxOrNull() ?: 1L)
        val step = (size.width - 4.dp.toPx()) / (values.size - 1).coerceAtLeast(1)
        var previous: Offset? = null
        values.forEachIndexed { index, value ->
            if (value == null) {
                previous = null
                return@forEachIndexed
            }
            val point =
                Offset(
                    2.dp.toPx() + index * step,
                    size.height -
                        2.dp.toPx() -
                        (value.toFloat() / maximum) * (size.height - 4.dp.toPx()),
                )
            val from = previous
            if (from != null) {
                val path =
                    Path().apply {
                        moveTo(from.x, from.y)
                        val mid = (from.x + point.x) / 2
                        cubicTo(mid, from.y, mid, point.y, point.x, point.y)
                    }
                drawPath(path, color, style = Stroke(width = 1.65.dp.toPx(), cap = StrokeCap.Round))
                path.lineTo(point.x, size.height)
                path.lineTo(from.x, size.height)
                path.close()
                drawPath(
                    path,
                    Brush.verticalGradient(listOf(color.copy(alpha = .21f), Color.Transparent)),
                )
            } else drawCircle(color, 1.6.dp.toPx(), point)
            previous = point
        }
    }
}
