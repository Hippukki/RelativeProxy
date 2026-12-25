// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/** Определить все группы, на которые повлияет удаление подключений или смена резерва. */
internal fun ClientSettings.affected(ids: Set<String>): List<RouteGroup> {
    val affectedPools = pools.filter { it.members.any(ids::contains) }.map { it.id }.toSet()
    return allGroups.filter { group ->
        group.target == "active" && activeId in ids ||
            group.target == "profile" && group.ref in ids ||
            group.target == "pool" && group.ref in affectedPools ||
            group.backup in ids
    }
}

/** Проверить недопустимое совпадение основного и резервного выходов. */
internal fun ClientSettings.overlapsBackup(group: RouteGroup): Boolean {
    val backup = group.backup ?: return false
    return when (group.target) {
        "profile" -> group.ref == backup
        "active" -> activeId == backup
        "pool" -> pools.any { it.id == group.ref && backup in it.members }
        else -> false
    }
}

/** Получить ключи основных, закреплённых и резервных серверов всех маршрутов. */
internal fun ClientSettings.referenced(): Set<String> {
    val usedPools = allGroups.filter { it.target == "pool" }.map { it.ref }.toSet()
    val result = pools.filter { it.id in usedPools }.flatMapTo(mutableSetOf()) { it.members }
    for (group in allGroups) {
        if (group.target == "profile") result += requireNotNull(group.ref)
        group.backup?.let { result += it }
    }
    if (single || allGroups.any { it.target == "active" }) activeId?.let { result += it }
    return result
}

/** Заменить ссылки в черновике или приостановить затронутые группы до ручного выбора. */
internal fun ClientSettings.removeConnection(id: String, replacement: String?) =
    applyReplacements(mapOf(id to replacement))

/** Применить решения по нескольким удалённым выходам за один проход по общим группам. */
internal fun ClientSettings.applyReplacements(replacements: Map<String, String?>): ClientSettings {
    if (replacements.isEmpty()) return this
    val available = connections.mapTo(mutableSetOf()) { it.id } - replacements.keys
    for ((id, replacement) in replacements) {
        checkId(id)
        if (replacement != null && replacement !in available)
            throw DisplayIssue("Выбранная замена недоступна. Проверьте подключения.")
    }
    val paused = affected(replacements.filterValues { it == null }.keys).map { it.id }.toSet()
    /** Приостановить только зависимые правила или применить подтверждённые замены. */
    fun update(group: RouteGroup): RouteGroup =
        group.copy(
            paused = group.paused || group.id in paused,
            ref =
                if (group.target == "profile") replacements[group.ref] ?: group.ref else group.ref,
            backup = replacements[group.backup] ?: group.backup,
        )

    val next =
        copy(
            activeId = if (activeId in replacements) replacements[activeId] else activeId,
            connections = connections.filterNot { it.id in replacements },
            groups = groups.map(::update),
            rest = update(rest),
            pools =
                pools.map { pool ->
                    pool.copy(
                        members = pool.members.map { replacements[it] ?: it }.distinct(),
                        pin = replacements[pool.pin] ?: pool.pin,
                    )
                },
        )
    val conflict = next.allGroups.find { !it.paused && next.overlapsBackup(it) }
    if (conflict != null)
        throw DisplayIssue(
            "В группе «" +
                conflict.name +
                "» резерв совпадает с основным выходом. Выберите другую замену."
        )
    return next
}
