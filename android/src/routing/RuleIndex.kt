// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Один набор эффективных условий для прогноза и сборки конфигурации.
 *
 * @param groups Действующие назначения с обязательным общим маршрутом.
 * @param catalog Версия сервиса для раскрытия условий групп.
 */
internal class RuleIndex(groups: List<RouteGroup>, catalog: ServiceCatalog) {
    /** Условие на нормализованное имя сайта или приложения. */
    private val index = linkedMapOf<String, RuleMatch>()

    /** Группа остального трафика. */
    val rest = groups.single { it.id == ExitRoute.DEFAULT }

    /** Разрешённые условия для формирования сетевого плана. */
    val entries
        get() = index.values

    init {
        val declared = linkedMapOf<String, RouteGroup>()
        for (group in groups.sortedByDescending { it.alwaysDirect }) for (member in group.items) {
            if (member.kind == "service") {
                val previous = declared.put(member.name, group)
                if (previous != null)
                    throw RuleConflict(RuleMatch(previous, member), RuleMatch(group, member))
            } else add(RuleMatch(group, member))
        }
        for ((id, group) in declared) {
            val service = catalog.get(id)
            for (member in service.members) {
                if (
                    member.kind == "full" &&
                        index["domain/${member.name}"]?.services?.isEmpty() == true
                )
                    continue
                add(RuleMatch(group, member, listOf(service)))
            }
        }
    }

    /** Выбрать приоритет без зависимости от порядка сохранения. */
    private fun add(match: RuleMatch) {
        val key = requireNotNull(match.member).key
        val old = index[key]
        when {
            old == null || match.priority > old.priority -> index[key] = match
            match.priority < old.priority -> return
            match.group.id != old.group.id -> throw RuleConflict(old, match)
            else -> index[key] = old.copy(services = old.services + match.services)
        }
    }

    /** Проверить приложение и точные метки домена без обращения к сети. */
    fun match(app: String?, domain: String?): RuleMatch {
        val application = index["android/" + app.orEmpty()]
        if (application?.group?.alwaysDirect == true) return application
        val host = domain.orEmpty().lowercase().trimEnd('.')
        return site(host, exact = true) ?: application ?: RuleMatch(rest)
    }

    /** Проверяем полное имя ровно один раз. Поддомены наследуют только суффиксные условия. */
    private fun site(host: String, exact: Boolean): RuleMatch? {
        if (exact)
            index["full/$host"]?.let {
                return it
            }
        var name = host
        while (name.isNotEmpty()) {
            val kind = if ('.' in name) "domain" else "tld"
            index["$kind/$name"]?.let {
                return it
            }
            name = name.substringAfter('.', "")
        }
        return null
    }

    /** Для суффикса проверяем наследуемый маршрут отдельно от точного хоста на вершине. */
    fun owner(item: RouteMember): RouteGroup {
        val match =
            when (item.kind) {
                "full" -> site(item.name, exact = true)
                "domain",
                "tld" -> site(item.name, exact = false)
                else -> index[item.key]
            }
        return match?.group ?: rest
    }
}
