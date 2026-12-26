// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/** Краткая сводка и полный список из одной пары снимков после разрешения конфликтов. */
internal class CatalogImpact private constructor() {
    /** Условия и назначения без сокращений для отдельного просмотра. */
    val details = mutableListOf<String>()

    /** Риски и приоритетные примеры назначений приложений. */
    val summary = mutableListOf<String>()

    /** Число условий с риском потери покрытия, оплаты, прямого выхода или остановки. */
    val risks
        get() = warnings.values.sumOf { it.size }

    /** Риски объединяются только в сводке. В подробностях остаётся каждое условие. */
    private val warnings = linkedMapOf<String, MutableList<String>>()

    /** Количество добавленных условий. */
    var added = 0
        private set

    /** Количество удалённых условий. */
    var removed = 0
        private set

    /** Прогноз привязан к типу условия, включая различие хоста и поддоменов. */
    private fun record(
        item: RouteMember,
        adding: Boolean,
        original: CatalogDestinations,
        updated: CatalogDestinations,
    ) {
        if (adding) added++ else removed++
        val from = original.resolve(item)
        val to = updated.resolve(item)
        val lost = to.id == null && from.id != null
        val warning = lost || from.id != to.id && to.risk
        val direction = from.text + " → " + to.text + (if (lost) " · потеря покрытия" else "")
        val mark = if (warning) "⚠ " else ""
        val sign = if (adding) "+" else "−"
        details += "$sign $mark${item.kind}:${item.name}   $direction"
        if (warning) warnings.getOrPut(direction) { mutableListOf() } += item.name
    }

    /** Объединяем совпадающие направления и показываем возможные выходы приложений один раз. */
    private fun summarize(original: CatalogDestinations, updated: CatalogDestinations) {
        if (details.isEmpty()) return
        for ((direction, names) in warnings.entries.take(2)) {
            val more = if (names.size > 2) " и ещё " + (names.size - 2) else ""
            summary += names.take(2).joinToString() + more + "\n" + direction
        }
        if (updated.dependsOnApp) {
            val title = "После изменения · по правилу приложения"
            summary += title + "\n" + updated.programs(true).joinToString("\n")
            details += title
            details += updated.programs(false)
        }
        if (original.dependsOnApp) {
            details += "До изменения · по правилу приложения"
            details += original.programs(false)
        }
        if (original.hasDirectOverride || updated.hasDirectOverride)
            details += "«Всегда напрямую» для приложения важнее доменных условий."
    }

    companion object {
        /** Сравнение не меняет ни сохранённые данные, ни действующий VPN. */
        fun compare(before: ClientSettings, after: ClientSettings): CatalogImpact {
            val impact = CatalogImpact()
            if (before.catalog == after.catalog) return impact
            val old = ServiceCatalog.read(before.catalog)
            val proposed = ServiceCatalog.read(after.catalog)
            val original = CatalogDestinations(before)
            val updated = CatalogDestinations(after)
            val previous = ServiceCatalog.used(before).associateWith(old::get)
            val next = ServiceCatalog.used(after).associateWith(proposed::get)
            for (id in previous.keys + next.keys) {
                val first = previous[id]
                val last = next[id]
                val from = first?.members.orEmpty().toSet()
                val to = last?.members.orEmpty().toSet()
                if (
                    first?.release == last?.release &&
                        first?.coverage == last?.coverage &&
                        from == to
                )
                    continue
                val tag = if (last == null) "снято" else last.release ?: "локально"
                impact.details +=
                    (last ?: requireNotNull(first)).name +
                        " · " +
                        (first?.release ?: "локально") +
                        " → " +
                        tag
                if (last != null) impact.details += last.coverage
                for (item in from - to) impact.record(item, false, original, updated)
                for (item in to - from) impact.record(item, true, original, updated)
            }
            impact.summarize(original, updated)
            return impact
        }
    }
}
