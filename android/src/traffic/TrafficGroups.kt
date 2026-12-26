// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Суммировать по постоянному ключу даже при смене сервера или названия. Подпись нужна лишь для
 * вывода.
 */
internal fun ClientSettings.trafficGroups(
    rows: List<TrafficRow>
): List<Pair<String, List<TrafficRow>>> {
    val names = allGroups.associate { it.id to it.name }
    val buckets = rows.groupBy { it.key.group }.toSortedMap()
    val titles =
        buckets.entries.groupBy { (_, items) -> items.last().key.groupTitle(names).lowercase() }
    return titles.values.flatMap { matches ->
        matches.mapIndexed { index, (_, items) ->
            val title = items.last().key.groupTitle(names)
            val label = if (matches.size == 1) title else "$title · ${index+1}"
            label to items
        }
    }
}

/** Использовать последнее имя удалённой группы, не меняя названия служебных категорий. */
private fun TrafficKey.groupTitle(names: Map<String, String>) =
    if (group == "internal" || group == "unknown") label else names[group] ?: "$label · удалена"
