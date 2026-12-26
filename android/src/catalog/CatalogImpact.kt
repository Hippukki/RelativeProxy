// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/** Сравниваем уже разрешённые назначения, включая переходы на общий платный или прямой выход. */
internal object CatalogImpact {
    /** Черновик пересчитывается после каждого выбора владельца конфликта. */
    fun compare(before: ClientSettings, after: ClientSettings): List<String> {
        if (before.catalog == after.catalog) return emptyList()
        val old = ServiceCatalog.read(before.catalog)
        val proposed = ServiceCatalog.read(after.catalog)
        val original = SessionPlan(before.copy(single = false))
        val updated = SessionPlan(after.copy(single = false))
        val fromLabels = targets(original)
        val toLabels = targets(updated)
        val previous = ServiceCatalog.used(before).associateWith(old::get)
        val next = ServiceCatalog.used(after).associateWith(proposed::get)
        fun change(item: RouteMember): String {
            val from = original.index.owner(item)
            val to = updated.index.owner(item)
            val lost = to == updated.index.rest && from != original.index.rest
            val (destination, risk) = toLabels.getValue(to.id)
            val mark = if (lost || from.id != to.id && risk) "⚠ " else ""
            val reason = if (lost) " · потеря покрытия" else ""
            return "$mark${item.kind}:${item.name}   " +
                fromLabels.getValue(from.id).first +
                " → " +
                destination +
                reason
        }
        return buildList {
            for (id in previous.keys + next.keys) {
                val first = previous[id]
                val last = next[id]
                if (
                    first?.release == last?.release &&
                        first?.coverage == last?.coverage &&
                        first?.members == last?.members
                )
                    continue
                val from = first?.members.orEmpty().toSet()
                val to = last?.members.orEmpty().toSet()
                val tag = if (last == null) "снято" else last.release ?: "локально"
                add(
                    (last ?: requireNotNull(first)).name +
                        " · " +
                        (first?.release ?: "локально") +
                        " → " +
                        tag
                )
                if (last != null) add(last.coverage)
                for (item in from - to) add("− " + change(item))
                for (item in to - from) add("+ " + change(item))
            }
        }
    }

    /**
     * Подписи рассчитываем один раз по выходам плана с учётом закрепления и разрешённого резерва.
     */
    private fun targets(plan: SessionPlan): Map<String, Pair<String, Boolean>> {
        val profiles = plan.settings.connections.associateBy { it.id }
        return plan.routes.associate { route ->
            val group = plan.groupsById.getValue(route.id)
            val title = if (route.id == ExitRoute.DEFAULT) "Остальной трафик" else group.name
            val paid = route.servers.any { plan.servers.getValue(it).isProxy }
            val direction =
                when {
                    route.directOnly -> "напрямую"
                    route.servers.isEmpty() -> "остановлено"
                    else ->
                        buildString {
                            append(
                                plan.poolFor(group)?.name
                                    ?: profiles.getValue(route.servers.first()).name
                            )
                            if (paid) append(" · платный прокси")
                            if (route.allowDirect) append(" · при отказе напрямую")
                        }
                }
            val risk = paid || route.allowDirect || route.servers.isEmpty()
            route.id to ("$title · $direction" to risk)
        }
    }
}
