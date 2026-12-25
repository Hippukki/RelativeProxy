// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.view.KeyEvent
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
 * @property preview Показать выбранный день или вернуть итог периода.
 */
internal class TrafficChart(
    context: Context,
    private val values: List<Pair<LocalDate, Long?>>,
    private val accent: Int,
    private val preview: (String?) -> Unit,
) : View(context) {
    /** Кисть столбцов, шкалы и подписи. */
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)

    /** Индекс закреплённой даты или минус один для всего периода. */
    private var selected = -1

    /** Выбранная касанием дата до обработки действия. */
    private var touched: Int? = null

    /** Самая большая передача на диаграмме в байтах. */
    private val maximum = values.maxOfOrNull { it.second ?: 0 }?.coerceAtLeast(1L) ?: 1L

    /** Подписи нижней шкалы. */
    private val labels =
        values.map { (day, _) ->
            day.format(DateTimeFormatter.ofPattern("d MMM", Locale.forLanguageTag("ru")))
        }

    init {
        isClickable = true
        isFocusable = true
        contentDescription = "Расход по дням. Нажмите на столбец для просмотра."
    }

    /** Зафиксировать день, не мешая вертикальной прокрутке экрана. */
    override fun onTouchEvent(event: MotionEvent): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> isPressed = true
            MotionEvent.ACTION_CANCEL -> isPressed = false
            MotionEvent.ACTION_UP -> {
                isPressed = false
                val index =
                    (event.x * values.size / width.coerceAtLeast(1))
                        .toInt()
                        .coerceIn(0, values.lastIndex)
                touched = if (index == selected) -1 else index
                return performClick()
            }
        }
        return true
    }

    /** Перебирать значения с аппаратной клавиатуры. */
    override fun onKeyDown(keyCode: Int, event: KeyEvent): Boolean {
        touched =
            when (keyCode) {
                KeyEvent.KEYCODE_DPAD_LEFT -> if (selected < 0) values.lastIndex else selected - 1
                KeyEvent.KEYCODE_DPAD_RIGHT ->
                    if (selected == values.lastIndex) -1 else selected + 1
                else -> return super.onKeyDown(keyCode, event)
            }
        return performClick()
    }

    /** Обновить доступное описание даже при вызове через TalkBack. */
    override fun performClick(): Boolean {
        selected = touched ?: if (selected < values.lastIndex) selected + 1 else -1
        touched = null
        val reading =
            if (selected < 0) null
            else labels[selected] + " · " + TrafficDates.format(values[selected].second)
        contentDescription = reading ?: "За весь период"
        preview(reading)
        invalidate()
        super.performClick()
        return true
    }

    /** Нарисовать столбцы и несколько дат без замены пропущенных измерений нулём. */
    override fun onDraw(canvas: Canvas) {
        val step = width.toFloat() / values.size
        val barWidth = minOf(step * .72f, context.dp(30).toFloat())
        val bottom = height - context.dp(26).toFloat()
        drawGrid(canvas, bottom)
        for ((index, pair) in values.withIndex()) {
            val left = step * (index + .5f) - barWidth / 2
            val amount = pair.second
            if (amount == null) {
                paint.color = Hint
                canvas.drawCircle(
                    left + barWidth / 2,
                    bottom - context.dp(2),
                    context.dp(1).toFloat(),
                    paint,
                )
                continue
            }
            paint.color = accent
            paint.alpha = if (index == selected) 255 else 186
            val barHeight = maxOf(1f, (bottom - context.dp(10)) * amount.toFloat() / maximum)
            val curve = context.dp(2).toFloat()
            canvas.drawRoundRect(
                left,
                bottom - barHeight,
                left + barWidth,
                bottom,
                curve,
                curve,
                paint,
            )
        }
        drawDates(canvas)
    }

    /** Нарисовать шкалу от базовой линии до максимума диапазона. */
    private fun drawGrid(canvas: Canvas, bottom: Float) {
        paint.strokeWidth = context.dp(1).toFloat()
        paint.color = Border
        for (index in 0..4) {
            val top = bottom - (bottom - context.dp(9)) * index / 4f
            canvas.drawLine(0f, top, width.toFloat(), top, paint)
        }
    }

    /** Подписать крайние дни и середину, оставляя место под столбцами. */
    private fun drawDates(canvas: Canvas) {
        paint.color = Soft
        paint.textSize = context.dp(11).toFloat()
        paint.textAlign = Paint.Align.LEFT
        canvas.drawText(labels.first(), 0f, height - context.dp(5).toFloat(), paint)
        paint.textAlign = Paint.Align.RIGHT
        canvas.drawText(labels.last(), width.toFloat(), height - context.dp(5).toFloat(), paint)
        if (values.size > 2) {
            paint.textAlign = Paint.Align.CENTER
            canvas.drawText(
                labels[values.size / 2],
                width / 2f,
                height - context.dp(5).toFloat(),
                paint,
            )
        }
    }
}
