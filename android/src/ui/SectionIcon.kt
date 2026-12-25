// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.view.View

/**
 * Масштабируемые знаки нижней навигации и направлений на обзоре.
 *
 * @param context Источник ресурсов и масштаба экрана.
 * @property section Раздел с постоянным текстовым названием.
 * @property tint Цвет штриха в текущем состоянии.
 */
internal class SectionIcon(context: Context, private val section: Int, private val tint: Int) :
    View(context) {
    /** Одна кисть для всех элементов знака. */
    private val stroke =
        Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = tint
            style = Paint.Style.STROKE
            strokeWidth = 1.8f
            strokeCap = Paint.Cap.ROUND
            strokeJoin = Paint.Join.ROUND
        }

    /** Вписать символ в квадрат, не растягивая его при смене ширины. */
    override fun onDraw(canvas: Canvas) {
        val size = minOf(width, height)
        canvas.save()
        canvas.translate((width - size) / 2f, (height - size) / 2f)
        canvas.scale(size / 24f, size / 24f)
        when (section) {
            HOME_PAGE -> {
                canvas.drawCircle(12f, 12f, 9f, stroke)
                canvas.drawOval(8f, 3f, 16f, 21f, stroke)
                canvas.drawLine(3f, 12f, 21f, 12f, stroke)
            }
            PROFILES_PAGE -> {
                for (top in listOf(4f, 14f)) {
                    canvas.drawRoundRect(3f, top, 21f, top + 6f, 2f, 2f, stroke)
                    canvas.drawPoint(7f, top + 3f, stroke)
                }
            }
            ROUTES_PAGE -> {
                canvas.drawCircle(5f, 18f, 2f, stroke)
                canvas.drawCircle(19f, 6f, 2f, stroke)
                canvas.drawCircle(19f, 18f, 2f, stroke)
                canvas.drawLine(7f, 18f, 17f, 18f, stroke)
                canvas.drawLine(11f, 18f, 11f, 9f, stroke)
                canvas.drawArc(11f, 6f, 17f, 12f, 180f, 90f, false, stroke)
                canvas.drawLine(14f, 6f, 17f, 6f, stroke)
            }
            TRAFFIC_PAGE -> {
                canvas.drawLine(4f, 19f, 4f, 15f, stroke)
                canvas.drawLine(9f, 19f, 9f, 11f, stroke)
                canvas.drawLine(14f, 19f, 14f, 7f, stroke)
                canvas.drawLine(19f, 19f, 19f, 3f, stroke)
            }
        }
        canvas.restore()
    }
}
