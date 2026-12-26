// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.BufferedReader
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.atan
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
        /** Глубина определяет яркость и размер точек суши. */
        val depth: Float
            get() = sqrt(maxOf(0f, 1 - x * x - y * y))

        /** При приближении к горизонту глубина стремится к нулю вместе с яркостью. */
        val visibility: Float
            get() = minOf(1f, 4 * depth)
    }

    /** Положение страны на сфере или направление камеры. */
    private class Point3(val x: Double, val y: Double, val z: Double) {
        /** Перевести широту и долготу в градусах в координаты на единичной сфере. */
        constructor(lat: Double, lon: Double) : this(
            cos(lat * PI / 180) * sin(lon * PI / 180),
            sin(lat * PI / 180),
            cos(lat * PI / 180) * cos(lon * PI / 180),
        )

        /** Скалярное произведение для проверки видимости и длины хорды. */
        fun dot(other: Point3) = x * other.x + y * other.y + z * other.z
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

    /** Одна страна назначения на тип транспорта, даже если его выбрали несколько групп. */
    data class Exit(val country: String, val proxy: Boolean)

    /** Исходная сеть не является выходом профиля. */
    data class Routes(val origin: String? = null, val exits: List<Exit> = emptyList())

    /**
     * Дуга от страны сети к выходу. Цвет и высота зависят от транспорта.
     *
     * @param cosine Косинус угла между странами на сфере.
     */
    class Link(val start: Pin, val end: Pin, val proxy: Boolean, cosine: Double) {
        /** Половина центрального угла дуги. Знак определяет сторону изгиба. */
        private val halfAngle: Double

        /** Радиус в долях длины хорды с учётом направления изгиба. */
        private val radius: Double

        /** Смещение от центра окружности до хорды в долях радиуса. */
        private val baseline: Double

        init {
            // Середина хорды внутри сферы. Сначала поднимаем её до поверхности, затем над ней.
            val chord = sqrt(maxOf(0.0, 2 - 2 * cosine))
            val middle = sqrt(maxOf(1e-12, (1 + cosine) / 2))
            val height = minOf(1.0, .16 + .78 * chord) * (if (proxy) .56 else .74)
            val dx = (end.x - start.x).toDouble()
            val dy = (end.y - start.y).toDouble()
            val length = hypot(dx, dy)
            // Берём поперечную часть подъёма, чтобы дуга не заворачивала за дальнюю метку.
            val distance = (start.x * dy - start.y * dx) / length
            val rise = abs(distance) * ((1 + height) / middle - 1)
            // Дуга короче полуокружности даже для соседних стран. Импульс идёт с постоянной скоростью.
            val ratio = if (proxy) (rise / length).coerceIn(.18, .38) else (rise / length).coerceIn(.26, .47)
            halfAngle = 2 * atan(2 * ratio) * (if (distance < 0) -1 else 1)
            radius = .5 / sin(halfAngle)
            baseline = cos(halfAngle)
        }

        /** Линия и импульс используют одну кривую с закреплёнными концами. */
        fun at(t: Float): Pin {
            if (t <= 0f) return start
            if (t >= 1f) return end
            val angle = (2 * t - 1) * halfAngle
            val along = .5 + radius * sin(angle)
            val lift = radius * (cos(angle) - baseline)
            val dx = end.x - start.x
            val dy = end.y - start.y
            return Pin(
                (start.x + along * dx + lift * dy).toFloat(),
                (start.y + along * dy - lift * dx).toFloat(),
            )
        }
    }

    /** Положение Земли относительно отведённой ей области в пикселях. */
    data class Disc(val x: Float, val y: Float, val radius: Float)

    /** Только передняя полусфера. Масштаб подбирается для меток и дуг, а не для всего диска. */
    data class Frame(val pins: List<Pin>, val links: List<Link>, val land: List<Pin>) {
        /** Оставить место для свечения и сдвинуть материки в кадр, не смещая отдельные точки. */
        fun fit(width: Float, height: Float): Disc {
            val points = pins + links.flatMap { link -> (1..31).map { link.at(it / 32f) } }
            val left = (points.minOfOrNull { it.x } ?: 0f) - .14f
            val right = (points.maxOfOrNull { it.x } ?: 0f) + .14f
            val top = (points.minOfOrNull { it.y } ?: 0f) - .14f
            val bottom = (points.maxOfOrNull { it.y } ?: 0f) + .14f
            val r = minOf(width * .69f, height * .88f, width / (right - left), height / (bottom - top))
            val x = maxOf(-left * r, minOf(maxOf(r, width / 2), width - right * r))
            val y = maxOf(-top * r, minOf(r + height * .045f, height - bottom * r))
            return Disc(x, y, r)
        }
    }

    /** Не заменять неизвестную страну языком, регионом телефона или первым профилем. */
    fun active(plan: SessionPlan, status: Status): Routes {
        val exits = sortedSetOf(compareBy<Exit>({ it.country }, { it.proxy }))
        for (route in plan.routes) {
            val decision = status.decisionFor(plan.settings, route.id) ?: continue
            val id = decision.selected
            val server = plan.servers[id] ?: continue
            if (decision.pending || status.restriction(id) != null) continue
            val reading = status.checks[id] ?: continue
            val code = reading.country ?: continue
            if (reading.available && code in countries) exits += Exit(code, server.isProxy)
        }
        if (exits.isEmpty()) return Routes()
        val origin =
            if (plan.routes.any { it.allowDirect })
                status.checks[ExitRoute.DIRECT]?.takeIf { it.available }?.country
            else status.originCountry
        return Routes(origin?.takeIf { it in countries }, exits.toList())
    }

    /** Направить камеру по сумме векторов, включая страны по разные стороны 180-го меридиана. */
    fun project(routes: Routes): Frame {
        val codes = (listOfNotNull(routes.origin) + routes.exits.map { it.country }).distinct()
        val points = codes.map { countries.getValue(it) }
        var x = points.sumOf { it.x }
        var y = points.sumOf { it.y }
        var z = points.sumOf { it.z }
        val length = sqrt(x * x + y * y + z * z)
        // Если среднее скрывает одну из трёх стран, смотрим перпендикулярно их плоскости.
        // Тогда все три точки лежат на одинаковой глубине по эту сторону горизонта.
        if (points.size == 3 && points.any { x * it.x + y * it.y + z * it.z <= 0 }) {
            val (a, b, c) = points
            x = (b.y - a.y) * (c.z - a.z) - (b.z - a.z) * (c.y - a.y)
            y = (b.z - a.z) * (c.x - a.x) - (b.x - a.x) * (c.z - a.z)
            z = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x)
            if (x * a.x + y * a.y + z * a.z < 0) {
                x = -x
                y = -y
                z = -z
            }
        } else if (routes.origin != null && points.size > 3) {
            val a = points.first()
            if (x * a.x + y * a.y + z * a.z < .25 * length) {
                x = a.x
                y = a.y
                z = a.z
            }
        }
        var yaw = if (points.isEmpty()) .25 else atan2(x, z)
        var pitch = if (points.isEmpty()) .43 else atan2(y, hypot(x, z))
        if (routes.origin != null && points.size in 2..3) {
            sideView(points)?.let { view ->
                yaw = atan2(view.x, view.z)
                pitch = atan2(view.y, hypot(view.x, view.z))
            }
        } else if (length > .94 * points.size) pitch = pitch.coerceIn(-.6, .6)
        val east = sin(yaw)
        val forward = cos(yaw)
        val north = sin(pitch)
        val level = cos(pitch)

        fun projectPoint(p: Point3): Pin? {
            val distance = p.x * east + p.z * forward
            if (p.y * north + distance * level <= 0) return null
            return Pin(
                (p.x * forward - p.z * east).toFloat(),
                (distance * north - p.y * level).toFloat(),
            )
        }

        val pins = codes.associateWith { projectPoint(countries.getValue(it)) }
        val start = routes.origin?.let { pins[it] }
        val links = mutableListOf<Link>()
        if (start != null) {
            for (exit in routes.exits) {
                val end = pins[exit.country] ?: continue
                if (start != end) {
                    val cosine = points.first().dot(countries.getValue(exit.country))
                    links += Link(start, end, exit.proxy, cosine)
                }
            }
        }
        return Frame(pins.values.filterNotNull(), links.take(6), land.mapNotNull(::projectPoint))
    }

    /** Показать самую длинную дугу сбоку, сохраняя все страны перед горизонтом. */
    private fun sideView(points: List<Point3>): Point3? {
        val a = points.first()
        val b = points.drop(1).minBy(a::dot)
        val middle = Point3(a.x + b.x, a.y + b.y, a.z + b.z)
        val normal = Point3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x)
        val distance = sqrt(middle.dot(middle))
        val width = sqrt(normal.dot(normal))
        if (width < 1e-8) return null

        // Смотрим чуть южнее середины пути, чтобы вершина оказалась над глобусом.
        val side = if (normal.y > 0) -1 else 1
        for (step in 12 downTo 1) {
            val offset = side * step * .145 * distance / width
            val view = Point3(
                middle.x + offset * normal.x,
                middle.y + offset * normal.y,
                middle.z + offset * normal.z,
            )
            val margin = minOf(.18, .3 * distance) * sqrt(view.dot(view))
            if (points.all { it.dot(view) >= margin }) return view
        }
        return null
    }
}
