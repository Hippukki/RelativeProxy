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

    /** Индекс приоритетов активного режима. */
    val index = RuleIndex(groups, ServiceCatalog.read(settings.catalog))

    /** Нормализованные условия по группе для генератора ядра. */
    private val conditions = index.entries.groupBy { it.group.id }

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
            ) {
                val country =
                    if (g.target == "pool") settings.pools.find { it.id == g.ref }?.country
                    else null
                if (country == null || records.getValue(g.backup).country == country)
                    ids += g.backup
            }
        }
        val items = conditions[g.id].orEmpty().mapNotNull { it.member }
        return ExitRoute(
            g.id,
            ids,
            direct,
            items.filter { it.kind == "domain" }.map { it.name },
            items.filter { it.kind == "android" }.map { it.name },
            g.alwaysDirect,
            g.id == "v1-proxy" && settings.legacyRoutes && items.any { it.kind == "android" },
        )
    }

    /** Показать назначение с именем сервера и источником. */
    fun describe(id: String?): String {
        if (id == ExitRoute.DIRECT) return "Напрямую"
        if (id == null || id == ExitRoute.BLOCK) return "Остановлено"
        val c = records[id] ?: return "Профиль недоступен"
        val source = sources[c.source]?.name ?: "Свой профиль"
        return (if (c.server.isProxy) "Прокси" else "VPN") + " · " + c.name + " · " + source
    }

    /** Оценить расход на файл, исключив служебный трафик. */
    fun estimate(id: String): String =
        when {
            id == ExitRoute.BLOCK -> "Передача остановлена."
            records[id]?.server?.isProxy == true -> "Файл 1 ГБ займёт около 1 ГБ пакета прокси."
            else -> "Файл 1 ГБ · из пакета прокси 0 ГБ."
        }
}
