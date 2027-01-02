// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate
import java.util.Locale

/**
 * Строка одной разбивки. Расход и доля рассчитаны до поиска и выбора столбца графика.
 *
 * @property key Постоянный ключ строки внутри разбивки.
 * @property title Название для показа и поиска.
 * @property amount Приём и отправка без округления.
 * @property share Часть расхода выбранных подключений за весь период от 0 до 1.
 */
internal data class TrafficItem(
    val key: String,
    val title: String,
    val amount: Usage,
    val share: Double,
) {
    /** Не терять малую ненулевую долю из-за округления. */
    fun percentage(): String =
        if (share > 0 && share < .001) "<0,1%"
        else
            String.format(Locale.forLanguageTag("ru-RU"), "%.1f", share * 100)
                .removeSuffix(",0") + "%"
}

/**
 * Варианты сортировки для кнопки и выпадающего списка.
 *
 * @property short Краткая подпись кнопки.
 * @property label Полное название пункта.
 */
internal enum class TrafficOrder(val short: String, val label: String) {
    MOST("Расход ↓", "Расход по убыванию"),
    LEAST("Расход ↑", "Расход по возрастанию"),
    NAME("Название", "По названию"),
}

private val byTitle =
    compareBy<TrafficItem, String>(String.CASE_INSENSITIVE_ORDER) { it.title }.thenBy { it.key }

/**
 * Строки в порядке убывания расхода для сводки и полного списка.
 *
 * @property rows Все строки текущей разбивки.
 */
internal class TrafficBreakdown(val rows: List<TrafficItem>) {
    /** Сортировать по исходным байтам, при равном расходе сохранять порядок по имени. */
    fun matches(query: String, order: TrafficOrder): List<TrafficItem> {
        val text = query.trim()
        val found = if (text.isEmpty()) rows else rows.filter { it.title.contains(text, true) }
        return when (order) {
            TrafficOrder.MOST -> found
            TrafficOrder.LEAST ->
                found.sortedWith(compareBy<TrafficItem> { it.amount.total }.then(byTitle))
            TrafficOrder.NAME -> found.sortedWith(byTitle)
        }
    }
}

/**
 * Одновременный снимок карточки направления, графика и трёх списков.
 *
 * @property overall Общий расход направления по всем подключениям.
 * @property profiles Профили для выбора, включая выбранный без измерений.
 * @property profile Действующий фильтр по подключению.
 * @property points Дневные значения с учётом фильтра.
 * @property total Итог графика за весь период с учётом фильтра.
 * @property lists Разбивки по группам, сервисам и приложениям.
 */
internal class TrafficSlice(
    val overall: Usage?,
    val profiles: List<String>,
    val profile: String?,
    val points: List<DayUsage>,
    val total: Usage?,
    val lists: List<TrafficBreakdown>,
)

/** Подготовить суммы и порядок строк один раз в фоновом потоке для всех вкладок. */
internal fun ClientSettings.trafficSlice(
    days: List<TrafficDay>,
    direction: String,
    requested: String?,
    installed: Map<String, String>,
): TrafficSlice {
    val all = days.daily(direction, null)
    val rows = days.flatMap { day -> day.rows.values.filter { it.key.direction == direction } }
    val profiles = rows.mapTo(linkedSetOf()) { it.key.profile }
    // Профиль из истории может быть удалён. Пустой интервал не снимает выбранный фильтр.
    if (requested != null) profiles.add(requested)
    val profile = requested
    val records = if (profile == null) rows else rows.filter { it.key.profile == profile }
    val points = if (profile == null) all else days.daily(direction, profile)
    val total = points.totals()

    /** Отсутствие сведений во всём периоде отличается от частичного учёта. */
    fun grouped(label: (TrafficRow) -> String?): List<Pair<String, List<TrafficRow>>> =
        if (records.none { label(it) != null }) emptyList()
        else records.groupBy { label(it) ?: "Без разбивки" }.toList()

    val lists =
        listOf(
                trafficGroups(records),
                grouped { it.key.service },
                grouped { row -> row.key.app?.let { installed[it] ?: it } },
            )
            .mapIndexed { index, groups ->
                val entries = groups.map { (name, items) ->
                    val amount = Usage(items.sumOf { it.down }, items.sumOf { it.up })
                    val bytes = total?.total ?: 0L
                    val share = if (bytes == 0L) 0.0 else amount.total.toDouble() / bytes
                    val key = if (index == 0) items.first().key.group else name
                    TrafficItem(key, name, amount, share)
                }
                val order = compareByDescending<TrafficItem> { it.amount.total }.then(byTitle)
                TrafficBreakdown(entries.sortedWith(order))
            }
    return TrafficSlice(all.totals(), profiles.toList(), profile, points, total, lists)
}

/**
 * Независимый снимок архива. Три интервала ссылаются на одни дневные записи.
 *
 * @property periods Срезы по начальной дате включительно. Отсутствие ключа означает ошибку чтения.
 * @property budgets Остатки пакетов на тот же момент, независимо от интервала графика.
 */
internal class TrafficHistory(
    val periods: Map<LocalDate, List<TrafficDay>>,
    val budgets: Map<String, TrafficSeed>,
)

/**
 * Один раз прочитать общую часть интервалов и пакеты под той же блокировкой, что и запись.
 * При ошибке в старом дне отдельно проверить более короткие интервалы.
 */
internal fun TrafficArchive.history(
    today: LocalDate,
    since: LocalDate,
    limits: List<TrafficLimit>,
): TrafficHistory = synchronized(this) {
    val periods = mutableMapOf<LocalDate, List<TrafficDay>>()
    var records: List<TrafficDay>? = null
    for (start in sortedSetOf(since, today.minusDays(6), today)) {
        if (records == null) records = runCatching { range(start, today) }.getOrNull()
        records?.let { periods[start] = it.dropWhile { day -> day.day.isBefore(start) } }
    }
    TrafficHistory(periods, seed(limits, today).associateBy { it.profile })
}
