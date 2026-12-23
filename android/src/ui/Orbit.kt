// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.graphics.*
import android.view.View
import kotlin.math.*

/**
 * Фон главного экрана с картой и дугами маршрутов.
 *
 * @param c Контекст экрана.
 */
class Orbit(c: Context) : View(c) {
    /** Кисть для отрисовки фоновых элементов. */
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)

    /**
     * Масштабировать композицию по размеру панели.
     *
     * @param canvas Холст Android.
     */
    override fun onDraw(canvas: Canvas) {
        val w = width.toFloat()
        val h = height.toFloat()
        val u = minOf(h / 148f, w / 247f)
        if (u <= 0) return
        val clip = Path()
        clip.addRoundRect(0f, 0f, w, h, 20 * u, 20 * u, Path.Direction.CW)
        canvas.clipPath(clip)
        p.shader =
            LinearGradient(
                0f,
                0f,
                w,
                h,
                0xff192838.toInt(),
                0xff0f4048.toInt(),
                Shader.TileMode.CLAMP,
            )
        canvas.drawRect(0f, 0f, w, h, p)
        canvas.translate(w - 50 * u, h + 3 * u)
        canvas.scale(u, u)
        p.shader = RadialGradient(0f, -52f, 119f, 0x443fecc8, 0x0040eec5, Shader.TileMode.CLAMP)
        canvas.drawCircle(0f, -52f, 119f, p)
        p.shader = null
        p.color = 0x664fe7cf
        drawLand(canvas)
        drawRoutes(canvas)
    }

    /**
     * Нарисовать точечные контуры суши.
     *
     * @param canvas Холст в координатах карты.
     */
    private fun drawLand(canvas: Canvas) {
        for (lat in -84..84 step 3) {
            val a = Math.toRadians(lat.toDouble())
            for (lon in -88..88 step 4) {
                val b = Math.toRadians(lon.toDouble())
                val x = (102 * cos(a) * sin(b)).toFloat()
                val y = (102 * sin(a)).toFloat()
                if (sin(a * 7 + b * 4) + sin(b * 5 - a * 2) + cos(b * 8 + a * 3) < -.8) continue
                canvas.drawCircle(
                    .93f * x + .37f * y,
                    -.37f * x + .93f * y,
                    if (x < -68) 0.6f else 1.04f,
                    p,
                )
            }
        }
    }

    /**
     * Нарисовать дуги и светящиеся точки.
     *
     * @param canvas Холст в координатах карты.
     */
    private fun drawRoutes(canvas: Canvas) {
        p.style = Paint.Style.STROKE
        p.strokeWidth = 1f
        p.color = 0x5548e8d2
        canvas.drawCircle(0f, 0f, 102f, p)
        for (i in 0..2) {
            val path = Path()
            path.moveTo(-124f, -25f - 25 * i)
            path.cubicTo(-70f, -126f - 15 * i, -15f, -96f + 40 * i, 67f, -34f - 44 * i)
            p.color = if (i == 1) 0x9945f5d2.toInt() else 0x5545dfcf
            canvas.drawPath(path, p)
            val m = PathMeasure(path, false)
            val xy = FloatArray(2)
            m.getPosTan(m.length * (.22f + .24f * i), xy, null)
            p.style = Paint.Style.FILL
            p.shader =
                RadialGradient(
                    xy[0],
                    xy[1],
                    13f,
                    0xa03fedcd.toInt(),
                    0x003fedcd,
                    Shader.TileMode.CLAMP,
                )
            p.color = Color.WHITE
            canvas.drawCircle(xy[0], xy[1], 13f, p)
            p.shader = null
            canvas.drawCircle(xy[0], xy[1], 2.35f, p)
            p.style = Paint.Style.STROKE
        }
        p.style = Paint.Style.FILL
    }
}
