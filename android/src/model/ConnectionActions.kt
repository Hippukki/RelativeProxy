// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/** Определить все группы, на которые повлияет удаление подключений или смена резерва. */
internal fun ClientSettings.affected(ids: Set<String>): List<RouteGroup> {
    val affectedPools = pools.filter { it.members.any(ids::contains) }.map { it.id }.toSet()
    return allGroups.filter { g ->
        g.target == "active" && activeId in ids ||
            g.target == "profile" && g.ref in ids ||
            g.target == "pool" && g.ref in affectedPools ||
            g.backup in ids
    }
}

/** Заменить ссылки в черновике или приостановить затронутые группы до ручного выбора. */
internal fun ClientSettings.removeConnection(id: String, replacement: String?): ClientSettings {
    checkId(id)
    require(replacement == null || replacement != id && connections.any { it.id == replacement })
    val affected = affected(setOf(id)).map { it.id }.toSet()
    fun change(g: RouteGroup): RouteGroup {
        if (g.id !in affected) return g
        if (replacement == null) return g.copy(paused = true)
        return g.copy(
            ref = if (g.target == "profile" && g.ref == id) replacement else g.ref,
            backup = if (g.backup == id) replacement else g.backup,
        )
    }
    return copy(
        activeId = if (activeId == id) replacement else activeId,
        connections = connections.filterNot { it.id == id },
        groups = groups.map(::change),
        rest = change(rest),
        pools =
            pools.map { pool ->
                if (replacement == null || id !in pool.members) pool
                else
                    pool.copy(
                        members = pool.members.map { if (it == id) replacement else it }.distinct(),
                        pin = if (pool.pin == id) replacement else pool.pin,
                    )
            },
    )
}
