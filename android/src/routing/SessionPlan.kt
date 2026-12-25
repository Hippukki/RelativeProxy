// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Согласованные правила и разрешённые серверы одного сеанса.
 *
 * @property settings Проверенная версия настроек до начала редактирования.
 */
internal class SessionPlan(val settings: ClientSettings) {
    /** Профили устройства по постоянным ключам. */
    private val records = settings.connections.associateBy { it.id }

    /** Источники для проверки истечения доступа. */
    private val sources = settings.subscriptions.associateBy { it.id }

    /** Активные группы, включая исключения независимо от выбранного режима. */
    val groups =
        if (settings.single) settings.groups.filter { it.alwaysDirect } + RouteGroup.rest(true)
        else settings.allGroups

    /** Назначения, подготовленные для сетевого ядра. */
    val routes = groups.map(::build)

    /** Только используемые серверы, включая явно разрешённые замены. */
    val servers =
        routes.flatMap { it.servers }.distinct().associateWith { records.getValue(it).server }

    /** Проверить срок доступа, в том числе после возврата устройства из сна. */
    fun expired(id: String, now: Long) =
        records[id]?.source?.let { sources[it]?.expired(now) } == true

    /** Не включать в выбор неизвестные узлы и серверы за пределами закреплённой страны. */
    private fun build(g: RouteGroup): ExitRoute {
        val ids = mutableListOf<String>()
        var direct = false
        if (!g.paused) {
            when (g.target) {
                "direct" -> direct = true
                "active",
                "profile" -> {
                    val key = if (g.target == "active") settings.activeId else g.ref
                    if (key != null && key in records) ids += key
                }
                "pool" ->
                    settings.pools
                        .find { it.id == g.ref }
                        ?.let { pool ->
                            ids +=
                                pool.members.filter { id ->
                                    id in records &&
                                        (pool.pin == null || pool.pin == id) &&
                                        (pool.country == null ||
                                            pool.country == records.getValue(id).country)
                                }
                        }
            }
            if (ids.isNotEmpty() && g.failure == "direct") direct = true
            if (
                ids.isNotEmpty() &&
                    g.failure == "backup" &&
                    g.backup != null &&
                    g.backup in records &&
                    g.backup !in ids
            )
                ids += g.backup
        }
        return ExitRoute(
            g.id,
            ids,
            direct,
            g.items.filter { it.kind == "domain" }.map { it.name },
            g.items.filter { it.kind == "android" }.map { it.name },
            g.alwaysDirect,
        )
    }
}
