// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.view.View

/**
 * Миниатюра расхода прокси по дням текущего пакета.
 *
 * @param context Контекст карточки.
 */
internal class UsageGraph(context: Context) : View(context) {
    /** График в единицах тарифа, включая пропуски в архиве. */
    private var values: List<Long?> = emptyList()

    /** Кисть линии и отдельных точек. */
    private val stroke =
        Paint(Paint.ANTI_ALIAS_FLAG).apply {
            strokeWidth = context.dp(2).toFloat()
            strokeCap = Paint.Cap.ROUND
            color = Amber
        }

    /** Путь между соседними днями, без накопления объектов при обновлении. */
    private val curve = Path()

    /** Обновить изображение только при изменении расхода или статуса. */
    fun update(days: List<Long?>, tint: Int) {
        if (values == days && stroke.color == tint) return
        values = days
        stroke.color = tint
        visibility = if (days.count { it != null } >= 2) VISIBLE else GONE
        invalidate()
    }

    /** Нарисовать линию только между соседними измерениями. */
    override fun onDraw(canvas: Canvas) {
        if (values.size < 2) return
        val peak = values.filterNotNull().maxOrNull()?.coerceAtLeast(1L) ?: return
        val pad = stroke.strokeWidth
        val step = (width - 2 * pad) / (values.size - 1)
        var previous: Float? = null
        stroke.style = Paint.Style.STROKE
        curve.rewind()
        values.forEachIndexed { index, amount ->
            if (amount == null) {
                previous = null
                return@forEachIndexed
            }
            val left = pad + index * step
            val top = height - pad - (height - 2 * pad) * amount.toFloat() / peak
            val prior = previous
            if (prior == null) {
                curve.moveTo(left, top)
                canvas.drawPoint(left, top, stroke)
            } else {
                val middle = left - step / 2
                curve.cubicTo(middle, prior, middle, top, left, top)
            }
            previous = top
        }
        canvas.drawPath(curve, stroke)
    }
}
