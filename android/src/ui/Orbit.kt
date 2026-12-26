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
import android.graphics.PorterDuff
import android.graphics.PorterDuffXfermode
import android.graphics.RadialGradient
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
    private var previous: Globe.Routes? = null

    /** Только один растр, без хранения предыдущих состояний подключения. */
    private var image: Bitmap? = null

    /** Видимые точки и независимые направления от общей исходной страны. */
    lateinit var frame: Globe.Frame
        private set

    /** Одна система координат для растра и световых импульсов. */
    lateinit var disc: Globe.Disc
        private set

    /** Перестроить фон только при смене размеров, страны сети или назначений групп. */
    fun background(width: Int, height: Int, routes: Globe.Routes): Bitmap {
        image?.let { if (it.width == width && it.height == height && previous == routes) return it }
        frame = globe.project(routes)
        disc = frame.fit(width.toFloat(), height.toFloat())
        val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        val rx = disc.rx
        val ry = disc.ry
        val paint = Paint(Paint.ANTI_ALIAS_FLAG)
        canvas.translate(disc.x, disc.y)
        val active = routes.exits.isNotEmpty()
        paint.shader = LinearGradient(
            0f, -ry, 0f, ry * .2f,
            if (active) Color.rgb(19, 96, 103) else Color.rgb(35, 67, 83),
            Color.rgb(12, 39, 59),
            Shader.TileMode.CLAMP,
        )
        canvas.drawOval(-rx, -ry, rx, ry, paint)
        paint.shader = null
        paint.color = if (active) Mint else Soft
        paint.alpha = if (active) 30 else 17
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = maxOf(.7f, rx * .0025f)
        val grid = Path()
        for (line in frame.grid) {
            var visible = false
            for (p in line) {
                if (p != null) {
                    if (visible) grid.lineTo(rx * p.x, ry * p.y) else grid.moveTo(rx * p.x, ry * p.y)
                }
                visible = p != null
            }
        }
        canvas.drawPath(grid, paint)
        paint.style = Paint.Style.FILL
        for (point in frame.land) {
            val depth = point.depth
            val size = maxOf(.55f, rx * .0054f) * (.64f + .43f * depth)
            paint.alpha = ((if (active) 202 else 110) * (.46f + .54f * depth)).toInt()
            canvas.drawCircle(rx * point.x, ry * point.y, size, paint)
        }
        paint.style = Paint.Style.STROKE
        paint.color = Mint
        if (active) {
            paint.alpha = 18
            paint.strokeWidth = rx * .029f
            canvas.drawOval(-rx, -ry, rx, ry, paint)
        }
        paint.alpha = if (active) 170 else 60
        paint.strokeWidth = maxOf(1f, rx * .005f)
        canvas.drawOval(-rx, -ry, rx, ry, paint)
        // Смягчаем срез только у фона, до нанесения меток.
        if (disc.x < rx) {
            val edge = -disc.x
            val fade = Paint().apply {
                shader = LinearGradient(
                    edge, 0f, edge + rx * .44f, 0f,
                    Color.TRANSPARENT, Color.WHITE, Shader.TileMode.CLAMP,
                )
                xfermode = PorterDuffXfermode(PorterDuff.Mode.DST_IN)
            }
            canvas.drawRect(edge, -disc.y, edge + rx * .44f, height - disc.y, fade)
        }
        paint.strokeJoin = Paint.Join.ROUND
        for (link in frame.links) {
            val path = Path()
            path.moveTo(link.start.x * rx, link.start.y * ry)
            for (point in link.points) path.lineTo(point.x * rx, point.y * ry)
            paint.color = if (link.proxy) Amber else Sky
            val opacity = minOf(link.start.visibility, link.end.visibility)
            // Мягкий ореол и тонкий светлый центр входят в кэш карты.
            paint.strokeWidth = maxOf(1f, rx * .037f)
            paint.alpha = (12 * opacity).toInt()
            canvas.drawPath(path, paint)
            paint.strokeWidth = maxOf(1f, rx * .019f)
            paint.alpha = (30 * opacity).toInt()
            canvas.drawPath(path, paint)
            paint.strokeWidth = maxOf(1f, rx * .008f)
            paint.alpha = (245 * opacity).toInt()
            canvas.drawPath(path, paint)
        }
        paint.style = Paint.Style.FILL
        for (pin in frame.pins) {
            val x = pin.x * rx
            val y = pin.y * ry
            paint.alpha = (160 * pin.visibility).toInt()
            paint.shader = RadialGradient(x, y, rx * .105f, Mint, Color.TRANSPARENT, Shader.TileMode.CLAMP)
            canvas.drawCircle(x, y, rx * .105f, paint)
            paint.shader = null
            paint.color = Color.rgb(8, 41, 54)
            paint.alpha = (220 * pin.visibility).toInt()
            canvas.drawCircle(x, y, rx * .025f, paint)
        }
        frame.links.firstOrNull()?.start?.let {
            paint.style = Paint.Style.STROKE
            paint.color = Mint
            paint.strokeWidth = maxOf(1f, rx * .006f)
            canvas.drawCircle(it.x * rx, it.y * ry, rx * .04f, paint)
        }
        // Обводка соседней страны не должна перекрывать светлый центр метки.
        paint.style = Paint.Style.FILL
        for (pin in frame.pins) {
            paint.color = Mint
            paint.alpha = (255 * pin.visibility).toInt()
            canvas.drawCircle(pin.x * rx, pin.y * ry, rx * .019f, paint)
            paint.color = Color.WHITE
            paint.alpha = (255 * pin.visibility).toInt()
            canvas.drawCircle(pin.x * rx, pin.y * ry, rx * .012f, paint)
        }
        previous = routes
        image = bitmap
        return bitmap
    }
}

/**
 * Глобус в отдельной области справа от кнопки и текста.
 *
 * @param context Окно обзора.
 * @property layer Кэш географии и текущих меток.
 * @property routes Страна сети и проверенные назначения.
 */
internal class Orbit(
    context: Context,
    private val layer: GlobeLayer,
    private val routes: Globe.Routes,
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

    /** На каждом кадре обновляются только кольца меток и световые точки на дугах. */
    override fun onDraw(canvas: Canvas) {
        if (width <= 0 || height <= 0) return
        val image = layer.background(width, height, routes)
        canvas.drawBitmap(image, 0f, 0f, null)
        if (
            layer.frame.pins.isEmpty() || !hasWindowFocus() || !isShown || windowVisibility != VISIBLE ||
                !ValueAnimator.areAnimatorsEnabled() || !getLocalVisibleRect(viewport)
        ) return
        val phase = SystemClock.uptimeMillis() % 3400 / 3400f
        canvas.save()
        canvas.translate(layer.disc.x, layer.disc.y)
        pulse(canvas, layer.disc, phase)
        canvas.restore()
        postInvalidateDelayed(50)
    }

    /** Все импульсы уходят от одной метки. Если начало неизвестно, пульсируют только выходы. */
    private fun pulse(canvas: Canvas, disc: Globe.Disc, phase: Float) {
        val frame = layer.frame
        val rx = disc.rx
        val ry = disc.ry
        val origin = frame.links.firstOrNull()?.start
        paint.color = Mint
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = maxOf(1f, rx * .007f)
        for (pin in frame.pins) {
            val wave = (2 * phase + (if (pin == origin) 0f else .46f)) % 1f
            paint.alpha = (190 * (1 - wave) * pin.visibility).toInt()
            canvas.drawCircle(pin.x * rx, pin.y * ry, rx * (.025f + .065f * wave), paint)
        }

        paint.style = Paint.Style.FILL
        for ((i, link) in frame.links.withIndex()) {
            val t = (phase + i * .42f) % 1
            val point = link.at(t)
            val intensity = minOf(link.start.visibility, link.end.visibility) * sin(PI * t)
            paint.color = if (link.proxy) Amber else Sky
            paint.alpha = (108 * intensity).toInt()
            canvas.drawCircle(point.x * rx, point.y * ry, rx * .033f, paint)
            paint.color = Color.WHITE
            paint.alpha = (255 * intensity).toInt()
            canvas.drawCircle(point.x * rx, point.y * ry, rx * .013f, paint)
        }
    }
}
