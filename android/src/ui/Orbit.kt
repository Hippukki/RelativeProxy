// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.animation.ValueAnimator
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PorterDuff
import android.graphics.PorterDuffXfermode
import android.graphics.RadialGradient
import android.graphics.Shader
import androidx.compose.animation.core.*
import androidx.compose.foundation.Canvas as ComposeCanvas
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.IntSize
import androidx.core.graphics.createBitmap
import androidx.core.graphics.withTranslation
import kotlin.math.PI
import kotlin.math.sin
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * Последняя проекция живёт вместе с окном и переживает обновление карточек при новой проверке.
 *
 * @property globe Суша и точки стран из общего с Windows атласа.
 */
internal class GlobeLayer(val globe: Globe) {
    /**
     * Геометрия и растр меняются вместе, чтобы точки не попадали на карту прошлого размера.
     *
     * @property routes Проверенные направления.
     * @property frame Точки и дуги в нормализованных координатах.
     * @property disc Положение сферы в пикселях.
     * @property bitmap Слой карты без движущихся импульсов.
     */
    class Image(
        val routes: Globe.Routes,
        val frame: Globe.Frame,
        val disc: Globe.Disc,
        val bitmap: Bitmap,
    )

    @Volatile private var last: Image? = null

    /** При возврате на обзор готовый слой доступен с первого кадра. */
    fun cached(size: IntSize, routes: Globe.Routes) = last?.takeIf {
        it.routes == routes && it.bitmap.width == size.width && it.bitmap.height == size.height
    }

    /** Перестроить фон вне потока интерфейса только при смене геометрии или стран. */
    @Synchronized
    fun render(size: IntSize, routes: Globe.Routes): Image {
        cached(size, routes)?.let {
            return it
        }
        val (width, height) = size
        val frame = globe.project(routes)
        val disc = frame.fit(width.toFloat(), height.toFloat())
        val bitmap = createBitmap(width, height)
        val canvas = Canvas(bitmap)
        val rx = disc.rx
        val ry = disc.ry
        val paint = Paint(Paint.ANTI_ALIAS_FLAG)
        canvas.translate(disc.x, disc.y)
        val active = routes.exits.isNotEmpty()
        paint.shader =
            LinearGradient(
                0f,
                -ry,
                0f,
                ry * .2f,
                if (active) Color.rgb(19, 96, 103) else Color.rgb(35, 67, 83),
                Color.rgb(12, 39, 59),
                Shader.TileMode.CLAMP,
            )
        canvas.drawOval(-rx, -ry, rx, ry, paint)
        paint.shader = null
        paint.color = if (active) Mint.toArgb() else Soft.toArgb()
        paint.alpha = if (active) 30 else 17
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = maxOf(.7f, rx * .0025f)
        val grid = Path()
        for (line in frame.grid) {
            var visible = false
            for (p in line) {
                if (p != null) {
                    if (visible) grid.lineTo(rx * p.x, ry * p.y)
                    else grid.moveTo(rx * p.x, ry * p.y)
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
        paint.color = Mint.toArgb()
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
            val fade =
                Paint().apply {
                    shader =
                        LinearGradient(
                            edge,
                            0f,
                            edge + rx * .44f,
                            0f,
                            Color.TRANSPARENT,
                            Color.WHITE,
                            Shader.TileMode.CLAMP,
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
            paint.color = if (link.proxy) Amber.toArgb() else Sky.toArgb()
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
            paint.shader =
                RadialGradient(
                    x,
                    y,
                    rx * .105f,
                    Mint.toArgb(),
                    Color.TRANSPARENT,
                    Shader.TileMode.CLAMP,
                )
            canvas.drawCircle(x, y, rx * .105f, paint)
            paint.shader = null
            paint.color = Color.rgb(8, 41, 54)
            paint.alpha = (220 * pin.visibility).toInt()
            canvas.drawCircle(x, y, rx * .025f, paint)
        }
        frame.links.firstOrNull()?.start?.let {
            paint.style = Paint.Style.STROKE
            paint.color = Mint.toArgb()
            paint.strokeWidth = maxOf(1f, rx * .006f)
            canvas.drawCircle(it.x * rx, it.y * ry, rx * .04f, paint)
        }
        // Обводка соседней страны не должна перекрывать светлый центр метки.
        paint.style = Paint.Style.FILL
        for (pin in frame.pins) {
            paint.color = Mint.toArgb()
            paint.alpha = (255 * pin.visibility).toInt()
            canvas.drawCircle(pin.x * rx, pin.y * ry, rx * .019f, paint)
            paint.color = Color.WHITE
            paint.alpha = (255 * pin.visibility).toInt()
            canvas.drawCircle(pin.x * rx, pin.y * ry, rx * .012f, paint)
        }
        return Image(routes, frame, disc, bitmap).also { last = it }
    }
}

/**
 * Векторная проекция пересчитывается только при смене геометрии, анимация обновляет световые точки.
 */
@Composable
internal fun Orbit(
    layer: GlobeLayer,
    plan: SessionPlan,
    status: Status,
    motion: Boolean,
    modifier: Modifier,
) {
    val routes = remember(plan, status) { layer.globe.active(plan, status) }
    var viewport by remember { mutableStateOf(IntSize.Zero) }
    val background by
        key(viewport, routes) {
            produceState(layer.cached(viewport, routes)) {
                if (value == null && viewport.width > 0 && viewport.height > 0) {
                    val measured = viewport
                    value = withContext(Dispatchers.Default) { layer.render(measured, routes) }
                }
            }
        }
    val paint = remember { Paint(Paint.ANTI_ALIAS_FLAG) }
    val phase =
        if (
            motion &&
                routes.exits.isNotEmpty() &&
                LocalWindowInfo.current.isWindowFocused &&
                ValueAnimator.areAnimatorsEnabled()
        ) {
            rememberInfiniteTransition(label = "Глобус")
                .animateFloat(
                    initialValue = 0f,
                    targetValue = 1f,
                    animationSpec = infiniteRepeatable(tween(3400, easing = LinearEasing)),
                    label = "Путь к серверу",
                )
        } else null
    ComposeCanvas(
        modifier.onSizeChanged { viewport = it }.semantics {
            background?.let { image ->
                if (image.routes.exits.isNotEmpty())
                    contentDescription = "Карта маршрутов. Проверено выходов · " + image.routes.exits.size
            }
        }
    ) {
        val image = background ?: return@ComposeCanvas
        drawIntoCanvas { output ->
            val canvas = output.nativeCanvas
            canvas.drawBitmap(image.bitmap, 0f, 0f, null)
            if (phase != null) {
                canvas.withTranslation(image.disc.x, image.disc.y) {
                    pulse(this, image.disc, image.frame, phase.value, paint)
                }
            }
        }
    }
}

/** Все импульсы уходят от одной метки. Если начало неизвестно, пульсируют только выходы. */
private fun pulse(
    canvas: Canvas,
    disc: Globe.Disc,
    frame: Globe.Frame,
    phase: Float,
    paint: Paint,
) {
    val rx = disc.rx
    val ry = disc.ry
    val origin = frame.links.firstOrNull()?.start
    paint.color = Mint.toArgb()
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
        paint.color = if (link.proxy) Amber.toArgb() else Sky.toArgb()
        paint.alpha = (108 * intensity).toInt()
        canvas.drawCircle(point.x * rx, point.y * ry, rx * .033f, paint)
        paint.color = Color.WHITE
        paint.alpha = (255 * intensity).toInt()
        canvas.drawCircle(point.x * rx, point.y * ry, rx * .013f, paint)
    }
}
