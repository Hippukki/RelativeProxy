// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.PorterDuff
import android.graphics.PorterDuffXfermode
import android.graphics.RectF
import android.graphics.Shader
import android.view.View

/**
 * Иллюстрация на правом краю карточки со свободным местом для статуса.
 *
 * @param context Контекст экрана.
 * @property image Общий с Windows рисунок с прозрачным фоном.
 */
internal class Orbit(context: Context, private val image: Bitmap) : View(context) {
    /** Фильтрация для промежуточных масштабов. */
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)

    /** Видимая область иллюстрации с сохранёнными пропорциями. */
    private val area = RectF()

    /** Снижать яркость дуг рядом с текстом без изменения самой иллюстрации. */
    private val fade = Paint().apply { xfermode = PorterDuffXfermode(PorterDuff.Mode.DST_IN) }

    /** Контур для одинакового результата на программном и аппаратном холсте. */
    private val mask = android.graphics.Path()

    /** Вычислить положение при повороте и изменении размера шрифта. */
    override fun onSizeChanged(width: Int, height: Int, previousWidth: Int, previousHeight: Int) {
        val radius = context.dp(17).toFloat()
        mask.rewind()
        mask.addRoundRect(
            0f,
            0f,
            width.toFloat(),
            height.toFloat(),
            radius,
            radius,
            android.graphics.Path.Direction.CW,
        )
        val artHeight = minOf(height * .88f, width * .44f)
        val artWidth = artHeight * image.width / image.height
        val right = width + artWidth * .36f
        area.set(right - artWidth, height - artHeight, right, height.toFloat())
        fade.shader =
            LinearGradient(
                0f,
                0f,
                0f,
                height.toFloat(),
                intArrayOf(Color.TRANSPARENT, 0x42ffffff, Color.WHITE),
                floatArrayOf(0f, .52f, .8f),
                Shader.TileMode.CLAMP,
            )
    }

    /** Разместить иллюстрацию у правого края без растягивания рисунка. */
    override fun onDraw(canvas: Canvas) {
        canvas.save()
        canvas.clipPath(mask)
        val layer = canvas.saveLayer(0f, 0f, width.toFloat(), height.toFloat(), null)
        canvas.drawBitmap(image, null, area, paint)
        canvas.drawRect(0f, 0f, width.toFloat(), height.toFloat(), fade)
        canvas.restoreToCount(layer)
        canvas.restore()
    }
}
