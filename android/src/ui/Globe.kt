// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.BufferedReader
import kotlin.math.PI
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.sin
import kotlin.math.sqrt

/**
 * Проекция общего с Windows атласа. Достаточно кода страны, координаты устройства не нужны.
 *
 * @param input Содержимое локального globe.txt.
 */
internal class Globe(input: BufferedReader) {
    /**
     * Точка на передней полусфере в радиусах диска.
     *
     * @property x Смещение вправо от центра.
     * @property y Смещение вниз от центра.
     */
    data class Pin(val x: Float, val y: Float) {
        /** При приближении к горизонту глубина стремится к нулю вместе с яркостью. */
        val visibility: Float
            get() = minOf(1f, 4 * sqrt(maxOf(0f, 1 - x * x - y * y)))

        /** Точка декоративной дуги. Все три опорные точки остаются внутри диска. */
        fun arc(to: Pin, t: Float): Pin {
            val dx = to.x - x
            val dy = to.y - y
            val length = hypot(dx, dy)
            if (length < .0001f) return this
            val bend = (length * .5f).coerceIn(.14f, .36f) / (if (dx < 0) -length else length)
            val cx = (x + to.x) / 2 + dy * bend
            val cy = (y + to.y) / 2 - dx * bend
            val scale = maxOf(1f, hypot(cx, cy))
            val s = 1 - t
            return Pin(
                s * s * x + 2 * t * s * cx / scale + t * t * to.x,
                s * s * y + 2 * t * s * cy / scale + t * t * to.y,
            )
        }
    }

    /** Координаты на единичной сфере по широте и долготе в градусах. */
    private class Point3(lat: Double, lon: Double) {
        /** Направление на восток. */
        val x = cos(lat * PI / 180) * sin(lon * PI / 180)

        /** Направление на северный полюс. */
        val y = sin(lat * PI / 180)

        /** Направление на нулевой меридиан на экваторе. */
        val z = cos(lat * PI / 180) * cos(lon * PI / 180)
    }

    /** Места подписей стран Natural Earth. */
    private val countries = mutableMapOf<String, Point3>()

    /** У полюсов число точек на параллели уменьшается вместе с длиной окружности. */
    private val land = mutableListOf<Point3>()

    init {
        input.forEachLine { line ->
            val (key, latitude, data) = line.split(' ')
            val lat = latitude.toDouble()
            if (key == "@") {
                data.forEachIndexed { index, cell ->
                    if (cell == 'x') land += Point3(lat, (index + .5) * 360 / data.length - 180)
                }
            } else countries[key] = Point3(lat, data.toDouble())
        }
    }

    /** Только проверенные выходы активных групп из той же версии настроек. */
    fun active(plan: SessionPlan, status: Status): List<String> {
        val codes = sortedSetOf<String>()
        for (route in plan.routes) {
            val decision = status.decisionFor(plan.settings, route.id) ?: continue
            val id = decision.selected
            if (decision.pending || id !in plan.servers || status.restriction(id) != null) continue
            val reading = status.checks[id] ?: continue
            val code = reading.country ?: continue
            if (reading.available && code in countries) codes += code
        }
        return codes.toList()
    }

    /** Направить камеру по сумме векторов, включая страны по разные стороны 180-го меридиана. */
    fun project(codes: List<String>, dot: (Float, Float, Float) -> Unit): List<Pin> {
        val points = codes.map { countries.getValue(it) }
        val x = points.sumOf { it.x }
        val y = points.sumOf { it.y }
        val z = points.sumOf { it.z }
        val yaw = if (points.isEmpty()) .25 else atan2(x, z)
        var pitch = if (points.isEmpty()) .43 else atan2(y, hypot(x, z))
        if (sqrt(x * x + y * y + z * z) > .94 * points.size) pitch = pitch.coerceIn(-.6, .6)
        val east = sin(yaw)
        val forward = cos(yaw)
        val north = sin(pitch)
        val level = cos(pitch)

        fun projectPoint(p: Point3, plot: (Float, Float, Float) -> Unit) {
            val distance = p.x * east + p.z * forward
            val depth = p.y * north + distance * level
            if (depth <= 0) return
            plot(
                (p.x * forward - p.z * east).toFloat(),
                (distance * north - p.y * level).toFloat(),
                depth.toFloat(),
            )
        }

        for (point in land) projectPoint(point, dot)
        val markers = mutableListOf<Pin>()
        for (point in points) projectPoint(point) { u, v, _ -> markers += Pin(u, v) }
        return markers
    }
}
