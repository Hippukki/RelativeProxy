// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Rect
import android.graphics.Shader
import android.os.SystemClock
import android.view.View
import android.view.ViewTreeObserver
import kotlin.math.PI
import kotlin.math.sin

/**
 * Последняя проекция живёт вместе с окном и переживает обновление карточек при новой проверке.
 *
 * @property globe Суша и точки стран из общего с Windows атласа.
 */
internal class GlobeLayer(val globe: Globe) {
    /** Состав меток уже построенной карты. */
    private var countries = emptyList<String>()

    /** Только один растр, без хранения предыдущих состояний подключения. */
    private var image: Bitmap? = null

    /** Координаты передней полусферы для анимации. */
    var pins = emptyList<Globe.Pin>()
        private set

    /** Перестроить фон при смене размера или состава подтверждённых стран. */
    fun background(side: Int, codes: List<String>): Bitmap {
        image?.let { if (it.width == side && countries == codes) return it }
        val bitmap = Bitmap.createBitmap(side, side, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        val r = side * .45f
        val paint = Paint(Paint.ANTI_ALIAS_FLAG)
        canvas.translate(side * .5f, side * .5f)
        val active = codes.isNotEmpty()
        paint.shader =
            LinearGradient(
                -r * .5f, -r, r * .5f, r,
                if (active) Color.rgb(26, 107, 111) else Color.rgb(35, 67, 83),
                Color.rgb(12, 31, 51),
                Shader.TileMode.CLAMP,
            )
        canvas.drawCircle(0f, 0f, r, paint)
        paint.shader = null
        paint.color = if (active) Mint else Soft
        pins =
            globe.project(codes) { x, y, depth ->
                val size = maxOf(.55f, r * .009f) * (.58f + .42f * depth)
                paint.alpha = ((if (active) 190 else 117) * (.15f + .85f * depth)).toInt()
                canvas.drawCircle(r * x, r * y, size, paint)
            }
        paint.style = Paint.Style.STROKE
        paint.color = Mint
        paint.alpha = if (active) 125 else 60
        paint.strokeWidth = maxOf(1f, r * .009f)
        canvas.drawCircle(0f, 0f, r, paint)
        paint.color = Color.rgb(168, 255, 242)
        paint.strokeWidth = maxOf(1f, r * .012f)
        for (i in 1 until minOf(pins.size, 6)) {
            val path = Path()
            path.moveTo(pins[0].x * r, pins[0].y * r)
            for (step in 1..32) {
                val point = pins[0].arc(pins[i], step / 32f)
                path.lineTo(point.x * r, point.y * r)
            }
            paint.alpha = (186 * minOf(pins[0].visibility, pins[i].visibility)).toInt()
            canvas.drawPath(path, paint)
        }
        paint.style = Paint.Style.FILL
        for (pin in pins) {
            paint.color = Mint
            paint.alpha = (60 * pin.visibility).toInt()
            canvas.drawCircle(pin.x * r, pin.y * r, r * .075f, paint)
            paint.color = Color.rgb(8, 41, 54)
            paint.alpha = (220 * pin.visibility).toInt()
            canvas.drawCircle(pin.x * r, pin.y * r, r * .034f, paint)
        }
        // Обводка соседней страны не должна перекрывать светлый центр метки.
        for (pin in pins) {
            paint.color = Mint
            paint.alpha = (255 * pin.visibility).toInt()
            canvas.drawCircle(pin.x * r, pin.y * r, r * .023f, paint)
            paint.color = Color.WHITE
            paint.alpha = (255 * pin.visibility).toInt()
            canvas.drawCircle(pin.x * r, pin.y * r, r * .014f, paint)
        }
        countries = codes
        image = bitmap
        return bitmap
    }
}

/**
 * Глобус в отдельной области справа от кнопки и текста.
 *
 * @param context Окно обзора.
 * @property layer Кэш географии и текущих меток.
 * @property codes Страны выбранных и проверенных выходов.
 */
internal class Orbit(
    context: Context,
    private val layer: GlobeLayer,
    private val codes: List<String>,
) : View(context), ViewTreeObserver.OnScrollChangedListener {
    /** Границы пересечения со ScrollView в координатах карточки. */
    private val viewport = Rect()

    /** Кисть импульса. */
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)

    /** Высоту строки задают подписи. После их замера LinearLayout растянет карту на эту высоту. */
    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        setMeasuredDimension(MeasureSpec.getSize(widthMeasureSpec), resolveSize(0, heightMeasureSpec))
    }

    /** Возобновить движение после возвращения карточки в видимую часть обзора. */
    override fun onScrollChanged() {
        if (getLocalVisibleRect(viewport)) invalidate()
    }

    /** Наблюдать прокрутку только пока карточка находится в окне. */
    override fun onAttachedToWindow() {
        super.onAttachedToWindow()
        viewTreeObserver.addOnScrollChangedListener(this)
    }

    /** Освободить подписку при смене страницы или обновлении карточек. */
    override fun onDetachedFromWindow() {
        viewTreeObserver.removeOnScrollChangedListener(this)
        super.onDetachedFromWindow()
    }

    /** Обновить статичный кадр после возврата в окно. */
    override fun onWindowFocusChanged(hasWindowFocus: Boolean) {
        super.onWindowFocusChanged(hasWindowFocus)
        invalidate()
    }

    /** На каждом кадре двигается только световая точка или кольцо. */
    override fun onDraw(canvas: Canvas) {
        val side = minOf(width, height)
        if (side <= 0) return
        val image = layer.background(side, codes)
        canvas.drawBitmap(image, (width - side) * .5f, (height - side) * .5f, null)
        if (
            layer.pins.isEmpty() || !hasWindowFocus() || !isShown || windowVisibility != VISIBLE ||
                !ValueAnimator.areAnimatorsEnabled() || !getLocalVisibleRect(viewport)
        ) return
        val phase = SystemClock.uptimeMillis() % 2800 / 2800f
        canvas.save()
        canvas.translate(width * .5f, height * .5f)
        pulse(canvas, side * .45f, phase)
        canvas.restore()
        postInvalidateDelayed(50)
    }

    /** Иллюстрация связи между видимыми странами без предположений о положении пользователя. */
    private fun pulse(canvas: Canvas, r: Float, phase: Float) {
        val pins = layer.pins
        paint.color = Mint
        if (pins.size == 1) {
            paint.style = Paint.Style.STROKE
            paint.strokeWidth = maxOf(1f, r * .014f)
            paint.alpha = (177 * (1 - phase) * pins[0].visibility).toInt()
            canvas.drawCircle(pins[0].x * r, pins[0].y * r, r * (.038f + .10f * phase), paint)
            return
        }
        paint.style = Paint.Style.FILL
        for (i in 1 until minOf(pins.size, 6)) {
            val t = (phase + (i - 1) * .23f) % 1
            val point = pins[0].arc(pins[i], t)
            val intensity = minOf(pins[0].visibility, pins[i].visibility) * sin(PI * t)
            paint.color = Mint
            paint.alpha = (78 * intensity).toInt()
            canvas.drawCircle(point.x * r, point.y * r, r * .039f, paint)
            paint.color = Color.WHITE
            paint.alpha = (255 * intensity).toInt()
            canvas.drawCircle(point.x * r, point.y * r, r * .014f, paint)
        }
    }
}
