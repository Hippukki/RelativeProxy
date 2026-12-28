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

        /** Даже у самого горизонта сохраняем контраст выбранной страны. */
        val visibility: Float
            get() = (5 * depth).coerceIn(.55f, 1f)
    }

    /** Положение страны на сфере или направление камеры. */
    private class Point3(val x: Double, val y: Double, val z: Double) {
        /** Перевести широту и долготу в градусах в координаты на единичной сфере. */
        constructor(
            lat: Double,
            lon: Double,
        ) : this(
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
     * Дуга Безье в плоскости проекции. Отсчёт всегда от сети к выходу.
     *
     * @property start Метка исходной страны.
     * @property end Метка подтверждённого выхода.
     * @property proxy Янтарная дуга для прокси, голубая для VPN.
     * @param paired Есть второе направление с близким азимутом.
     */
    class Link(val start: Pin, val end: Pin, val proxy: Boolean, paired: Boolean) {
        /** Одна ломаная для границ кадра, фоновой линии и импульса. */
        val points: List<Pin>

        /** Пройденное расстояние в радиусах от начала до каждого отсчёта. */
        private val distance: FloatArray

        init {
            // Задаём форму слева направо. При смене сторон разворачиваем только порядок обхода.
            val reverse = start.x > end.x
            val left = if (reverse) end else start
            val right = if (reverse) start else end
            val dx = right.x - left.x
            val dy = right.y - left.y
            val length = hypot(dx, dy)
            val side = if (left.x * dy < left.y * dx) -1f else 1f

            // Управляющие точки в долях хорды: вдоль неё и наружу от центра Земли.
            // Разводим близкие направления по высоте. У коротких дуг ограничиваем вынос вершины.
            val reach = minOf(.75f / length, .26f + 2.9f * length, 1.55f)
            val (first, second) =
                when {
                    paired && proxy -> Pin(.26f, .11f) to Pin(.78f, .19f)
                    paired -> Pin(.01f, .42f) to Pin(.64f, .44f)
                    proxy -> Pin(.01f, .49f) to Pin(.66f, .31f)
                    else -> Pin(.17f, .87f * reach) to Pin(1.06f, 1.15f * reach)
                }
            val steps = 64
            points =
                List(steps + 1) { index ->
                    if (index == 0) return@List start
                    if (index == steps) return@List end
                    val t = (if (reverse) steps - index else index).toFloat() / steps
                    val u = 1 - t
                    val a = 3 * u * u * t
                    val b = 3 * u * t * t
                    val along = a * first.x + b * second.x + t * t * t
                    val lift = side * (a * first.y + b * second.y)
                    Pin(left.x + dx * along + dy * lift, left.y + dy * along - dx * lift)
                }
            distance = FloatArray(points.size)
            for (i in 1..steps) {
                val p = points[i - 1]
                val q = points[i]
                distance[i] = distance[i - 1] + hypot(q.x - p.x, q.y - p.y)
            }
        }

        /** Найти точку по доле длины, чтобы свет не замедлялся на изгибе. */
        fun at(t: Float): Pin {
            if (t <= 0f) return start
            if (t >= 1f) return end
            val target = t * distance.last()
            val found = distance.binarySearch(target)
            if (found >= 0) return points[found]
            val i = found.inv()
            val f = (target - distance[i - 1]) / (distance[i] - distance[i - 1])
            val a = points[i - 1]
            val b = points[i]
            return Pin(a.x + (b.x - a.x) * f, a.y + (b.y - a.y) * f)
        }
    }

    /**
     * Вид сбоку в пикселях. По вертикали уменьшаем только проекцию, метки остаются круглыми.
     *
     * @property x Абсцисса центра.
     * @property y Ордината центра.
     * @property rx Горизонтальная полуось.
     * @property ry Вертикальная полуось.
     */
    data class Disc(val x: Float, val y: Float, val rx: Float, val ry: Float)

    /**
     * Содержимое видимой полусферы в радиусах.
     *
     * @property pins Метки стран.
     * @property links Независимые дуги от исходной сети.
     * @property land Точки суши.
     * @property grid Параллели и меридианы. Разрыв линии обозначает уход за горизонт.
     */
    class Frame(
        val pins: List<Pin>,
        val links: List<Link>,
        val land: List<Pin>,
        val grid: List<List<Pin?>>,
    ) {
        /** Оставить в кадре все метки и дуги со свечением, разрешив обрезку самой Земли. */
        fun fit(width: Float, height: Float): Disc {
            val points = pins + links.flatMap { it.points }
            val left = (points.minOfOrNull { it.x } ?: 0f) - .10f
            val right = (points.maxOfOrNull { it.x } ?: 0f) + .10f
            // Оставляем место под ореол над горизонтом даже без активных направлений.
            val top = minOf(-1.04f, (points.minOfOrNull { it.y } ?: -1f) - .10f)
            val bottom = (points.maxOfOrNull { it.y } ?: -.45f) + .10f
            // В широкой карточке виден горизонт, в узкой сохраняем округлость Земли.
            val radius = minOf(width * .607f, height * 1.35f)
            val aspect = minOf(.94f, height * 1.023f / radius)
            val rx = minOf(radius, width / (right - left), height / ((bottom - top) * aspect))
            val ry = rx * aspect
            val x = maxOf(-left * rx, minOf(width / 2 - .18f * rx, width - right * rx))
            val y = maxOf(-top * ry, minOf(height / 2 + .616f * ry, height - bottom * ry))
            return Disc(x, y, rx, ry)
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
        // Если страны видны в исходном ракурсе, смена выхода не сдвигает материки.
        val initial = Point3(14.0, -11.0)
        if (points.all { it.y >= .20 && it.dot(initial) >= .18 }) {
            yaw = atan2(initial.x, initial.z)
            pitch = atan2(initial.y, hypot(initial.x, initial.z))
        } else if (routes.origin != null && points.size in 2..3) {
            sideView(points)?.let { view ->
                yaw = atan2(view.x, view.z)
                pitch = atan2(view.y, hypot(view.x, view.z))
            }
        } else if (length > .94 * points.size) pitch = pitch.coerceIn(-.6, .6)
        val roll = 21 * PI / 180
        val tilt = sin(roll)
        val upright = cos(roll)
        val east = sin(yaw)
        val forward = cos(yaw)
        val north = sin(pitch)
        val level = cos(pitch)

        fun projectPoint(p: Point3): Pin? {
            val distance = p.x * east + p.z * forward
            if (p.y * north + distance * level <= 0) return null
            val u = p.x * forward - p.z * east
            val v = distance * north - p.y * level
            return Pin((u * upright - v * tilt).toFloat(), (u * tilt + v * upright).toFloat())
        }

        val pins = codes.associateWith { projectPoint(countries.getValue(it)) }
        val start = routes.origin?.let { pins[it] }
        val links = mutableListOf<Link>()
        if (start != null) {
            val exits =
                routes.exits
                    .mapNotNull { exit ->
                        pins[exit.country]?.takeIf { it != start }?.let { it to exit.proxy }
                    }
                    .take(6)
            for ((end, proxy) in exits) {
                val paired = exits.any { (other, type) ->
                    type != proxy && sameDirection(start, end, other)
                }
                links += Link(start, end, proxy, paired)
            }
        }
        val grid = mutableListOf<List<Pin?>>()
        for (lon in -180 until 180 step 15) {
            grid += (-90..90 step 5).map { projectPoint(Point3(it.toDouble(), lon.toDouble())) }
        }
        for (lat in -75..75 step 15) {
            grid += (-180..180 step 5).map { projectPoint(Point3(lat.toDouble(), it.toDouble())) }
        }
        return Frame(pins.values.filterNotNull(), links, land.mapNotNull(::projectPoint), grid)
    }

    /** Совпадающие или близкие направления из одной точки требуют разной высоты. */
    private fun sameDirection(start: Pin, a: Pin, b: Pin): Boolean {
        val x = a.x - start.x
        val y = a.y - start.y
        val u = b.x - start.x
        val v = b.y - start.y
        return x * u + y * v > .85f * hypot(x, y) * hypot(u, v)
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
            val view =
                Point3(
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
