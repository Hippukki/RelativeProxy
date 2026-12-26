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
        /** Глубина определяет яркость и размер точек суши. */
        val depth: Float
            get() = sqrt(maxOf(0f, 1 - x * x - y * y))

        /** При приближении к горизонту глубина стремится к нулю вместе с яркостью. */
        val visibility: Float
            get() = minOf(1f, 4 * depth)

        /** Точка декоративной дуги. Все три опорные точки остаются внутри диска. */
        fun arc(to: Pin, t: Float, proxy: Boolean): Pin {
            val dx = to.x - x
            val dy = to.y - y
            val length = hypot(dx, dy)
            if (length < .0001f) return this
            val bend = (length * .5f).coerceIn(.14f, .36f) / (if (proxy) length else -length)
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

    /** Одна страна назначения на тип транспорта, даже если его выбрали несколько групп. */
    data class Exit(val country: String, val proxy: Boolean)

    /** Исходная сеть не является выходом профиля. */
    data class Routes(val origin: String? = null, val exits: List<Exit> = emptyList())

    /** Обе дуги начинаются у сети пользователя. Цвет и сторона изгиба зависят от транспорта. */
    data class Link(val start: Pin, val end: Pin, val proxy: Boolean) {
        /** Положение импульса на общей с линией траектории. */
        fun at(t: Float) = start.arc(end, t, proxy)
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
        val yaw = if (points.isEmpty()) .25 else atan2(x, z)
        var pitch = if (points.isEmpty()) .43 else atan2(y, hypot(x, z))
        if (length > .94 * points.size) pitch = pitch.coerceIn(-.6, .6)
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
                if (start != end) links += Link(start, end, exit.proxy)
            }
        }
        return Frame(pins.values.filterNotNull(), links.take(6), land.mapNotNull(::projectPoint))
    }
}
