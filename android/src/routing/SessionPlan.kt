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

    /** Наборы серверов по ключам для построения маршрутов и проверки страны выхода. */
    private val pools = settings.pools.associateBy { it.id }

    /** Источники для проверки истечения доступа. */
    private val sources = settings.subscriptions.associateBy { it.id }

    /** Активные группы, включая исключения независимо от выбранного режима. */
    val groups =
        if (settings.single)
            settings.groups.filter { it.alwaysDirect } +
                RouteGroup.rest(true).copy(
                    groupIcon = settings.rest.groupIcon,
                    groupColor = settings.rest.groupColor,
                )
        else settings.allGroups

    /** Поиск условий и названия по постоянному ключу без повторных обходов при каждом измерении. */
    val groupsById = groups.associateBy { it.id }

    /** Принятая версия каталога для индекса и подписей этого сеанса. */
    val catalog = ServiceCatalog.read(settings.catalog)

    /** Индекс приоритетов активного режима. */
    val index = RuleIndex(groups, catalog)

    /** Нормализованные условия по группе для генератора ядра. */
    private val conditions = index.entries.groupBy { it.group.id }

    /**
     * Проверить, относится ли действующее решение к тем же условиям в сохранённой группе. Смена
     * выхода допускает сравнение. Перенос правила и обновление состава сервиса меняют адресатов
     * даже при прежнем ключе группы.
     */
    fun sameConditions(saved: SessionPlan, id: String): Boolean {
        val active = groupsById[id] ?: return false
        val next = saved.groupsById[id] ?: return false
        if (settings.single != saved.settings.single && !active.alwaysDirect) return false
        if (active.alwaysDirect != next.alwaysDirect) return false
        if (this === saved) return true
        if (active.items.toSet() != next.items.toSet()) return false
        val current = conditions[id].orEmpty().mapNotNull { it.member }.toSet()
        val future = saved.conditions[id].orEmpty().mapNotNull { it.member }.toSet()
        if (current != future) return false
        if (settings.excludedApps == saved.settings.excludedApps) return true
        return current.none {
            it.kind == "android" &&
                (it.name in settings.excludedApps) != (it.name in saved.settings.excludedApps)
        }
    }

    /** Назначения, подготовленные для сетевого ядра. */
    val routes = groups.map(::build)

    /** Только используемые серверы, включая явно разрешённые замены. */
    val servers =
        routes.flatMap { it.servers }.distinct().associateWith { records.getValue(it).server }

    /** Проверить срок доступа, в том числе после возврата устройства из сна. */
    fun expired(id: String, now: Long) =
        records[id]?.source?.let { sources[it]?.expired(now) } == true

    /** Получить набор только для назначения через группу серверов. */
    fun poolFor(group: RouteGroup): ServerPool? =
        if (group.target == "pool") pools[group.ref] else null

    /** Включить резерв при наличии основного назначения и соблюдении закреплённой страны. */
    private fun build(group: RouteGroup): ExitRoute {
        val pool = poolFor(group)
        val servers = primaryServers(group, pool).toMutableList()
        val direct =
            !group.paused &&
                (group.target == "direct" || servers.isNotEmpty() && group.failure == "direct")
        val backup = records[group.backup]
        if (
            servers.isNotEmpty() &&
                group.failure == "backup" &&
                backup != null &&
                backup.id !in servers
        ) {
            if (pool?.country == null || backup.country == pool.country) servers += backup.id
        }

        val items = conditions[group.id].orEmpty().mapNotNull { it.member }
        val domains = items.filter { it.kind == "domain" || it.kind == "tld" }.map { it.name }
        val applications = items.filter { it.kind == "android" }.map { it.name }
        val legacy = group.id == "v1-proxy" && settings.legacyRoutes && applications.isNotEmpty()
        return ExitRoute(
            group.id,
            servers,
            direct,
            domains,
            applications,
            group.alwaysDirect,
            legacy,
            items.filter { it.kind == "full" }.map { it.name },
        )
    }

    /**
     * Учесть закрепление при выборе основных серверов. Пропущенный профиль не заменяется
     * автоматически.
     */
    private fun primaryServers(group: RouteGroup, pool: ServerPool?): List<String> {
        if (group.paused) return emptyList()
        if (group.target == "active" || group.target == "profile") {
            val id = if (group.target == "active") settings.activeId else group.ref
            return listOfNotNull(records[id]?.id)
        }
        if (pool == null) return emptyList()
        return pool.members.filter { id ->
            val profile = records[id] ?: return@filter false
            (pool.pin == null || pool.pin == id) &&
                (pool.country == null || pool.country == profile.country)
        }
    }

    /** Показать назначение с именем сервера и источником. */
    fun describe(id: String?): String {
        if (id == ExitRoute.DIRECT) return "Напрямую"
        if (id == null || id == ExitRoute.BLOCK) return "Остановлено"
        val profile = records[id] ?: return "Профиль недоступен"
        val source = sources[profile.source]?.name ?: "Свой профиль"
        return (if (profile.server.isProxy) "Прокси" else "VPN") +
            " · " +
            profile.name +
            " · " +
            source
    }

    /** Оценить расход на файл, исключив служебный трафик. */
    fun estimate(id: String): String =
        when {
            id == ExitRoute.BLOCK -> "Передача остановлена."
            records[id]?.server?.isProxy == true -> "Файл 1 ГБ займёт около 1 ГБ пакета прокси."
            else -> "Файл 1 ГБ · из пакета прокси 0 ГБ."
        }
}
