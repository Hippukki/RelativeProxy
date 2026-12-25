// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.view.MotionEvent
import android.view.View
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import java.util.Locale

/**
 * Диаграмма по календарным дням с чтением точного объёма по касанию.
 *
 * @param context Источник ресурсов и масштаба экрана.
 * @property values Дни от начала периода до текущей даты и суммы, если доступны.
 * @property accent Цвет выбранного направления.
 */
internal class TrafficChart(
    context: Context,
    private val values: List<Pair<LocalDate, Long?>>,
    private val accent: Int,
) : View(context) {
    /** Кисть столбцов, шкалы и подписи. */
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)

    /** Индекс выделенной даты. */
    private var selected = values.lastIndex

    /** Самая большая передача на диаграмме в байтах. */
    private val maximum = values.maxOfOrNull { it.second ?: 0 }?.coerceAtLeast(1L) ?: 1L

    init {
        background = context.shape()
        isClickable = true
        isFocusable = true
        contentDescription = description()
    }

    /** Показать выбранный день и не подменять отсутствие данных нулём. */
    private fun description(): String {
        val (date, size) = values[selected]
        return date.format(DateTimeFormatter.ofPattern("d MMMM", Locale.forLanguageTag("ru"))) +
            " · " +
            TrafficDates.format(size)
    }

    /** Обновить выбранный день внутри доступной ширины. */
    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (event.actionMasked == MotionEvent.ACTION_UP) {
            val pad = context.dp(12)
            selected =
                (((event.x - pad) * values.size) / (width - 2 * pad).coerceAtLeast(1))
                    .toInt()
                    .coerceIn(0, values.lastIndex)
            return performClick()
        }
        return true
    }

    /** Синхронизировать подпись для службы доступности. */
    override fun performClick(): Boolean {
        contentDescription = description()
        invalidate()
        super.performClick()
        return true
    }

    /** Построить столбцы и короткие серые отметки на днях без измерений. */
    override fun onDraw(canvas: Canvas) {
        val pad = context.dp(12).toFloat()
        val step = (width - 2 * pad) / values.size
        val barWidth = minOf(step * .62f, context.dp(30).toFloat())
        val bottom = height - context.dp(42).toFloat()
        for ((index, pair) in values.withIndex()) {
            val left = pad + step * (index + .5f) - barWidth / 2
            val amount = pair.second
            paint.color = if (amount == null) Hint else accent
            paint.alpha = if (index == selected) 255 else 140
            val barHeight =
                if (amount == null) context.dp(2).toFloat()
                else maxOf(1f, (bottom - pad) * amount.toFloat() / maximum)
            canvas.drawRoundRect(left, bottom - barHeight, left + barWidth, bottom, 2f, 2f, paint)
        }
        paint.color = Text
        paint.textSize = context.dp(14).toFloat()
        canvas.drawText(description(), pad, height - pad, paint)
    }
}
