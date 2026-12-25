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
            for (member in service.members) add(RuleMatch(group, member, listOf(service)))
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
        var name = domain.orEmpty().lowercase().trimEnd('.')
        while (name.isNotEmpty()) {
            index["domain/$name"]?.let {
                return it
            }
            name = name.substringAfter('.', "")
        }
        return application ?: RuleMatch(rest)
    }
}
