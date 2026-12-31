// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/** Доступные для назначения подключения без истёкших подписок. */
internal fun ClientSettings.eligible(
    now: Long = System.currentTimeMillis() / 1000
): List<ConnectionRecord> {
    val expired = subscriptions.filter { it.expired(now) }.mapTo(hashSetOf()) { it.id }
    return connections.filterNot { it.source in expired }
}

/**
 * Быстрый выбор в карточке не меняет чужие группы и не расширяет разрешённые страны. Если пул
 * общий, отдельное закрепление получает собственную копию с тем же списком серверов.
 */
internal fun ClientSettings.selectGroupServer(groupId: String, serverId: String?): ClientSettings {
    val group =
        groups.find { it.id == groupId && !it.alwaysDirect }
            ?: throw DisplayIssue("Это назначение нельзя переключить из карточки.")
    if (single || group.disabled) throw DisplayIssue("Сначала включите правило в «Маршрутах».")
    val selected = eligible().find { it.id == serverId }
    if (serverId != null && selected == null)
        throw DisplayIssue("Сервер недоступен. Проверьте подписку.")
    val pool = pools.find { group.target == "pool" && it.id == group.ref }
    var nextPools = pools
    val changed =
        if (group.target == "pool") {
            if (
                pool == null ||
                    serverId != null &&
                        (serverId !in pool.members ||
                            pool.country != null && selected?.country != pool.country)
            )
                throw DisplayIssue("Сервер не входит в разрешённую группу.")
            val shared = allGroups.any {
                it.id != groupId && it.target == "pool" && it.ref == pool.id
            }
            val updated = pool.copy(pin = serverId)
            val reference =
                when {
                    updated == pool -> pool.id
                    !shared -> {
                        nextPools = pools.map { if (it.id == pool.id) updated else it }
                        pool.id
                    }
                    else -> {
                        if (pools.size >= ClientSettings.MAX_GROUPS)
                            throw DisplayIssue("Нет места для отдельного набора.")
                        val name =
                            (pool.name + " · " + group.name)
                                .take(74)
                                .dropLastWhile { it.isHighSurrogate() }
                                .trimEnd()
                        val unique =
                            generateSequence(1) { it + 1 }
                                .map { if (it == 1) name else "$name · $it" }
                                .first { candidate ->
                                    pools.none { it.name.equals(candidate, true) }
                                }
                        val own = updated.copy(id = newId(), name = unique)
                        nextPools = pools + own
                        own.id
                    }
                }
            group.copy(ref = reference, paused = false)
        } else {
            if (selected == null) throw DisplayIssue("Выберите сервер.")
            group.copy(target = "profile", ref = selected.id, paused = false, protectUnknownApp = false)
        }
    val next =
        copy(groups = groups.map { if (it.id == groupId) changed else it }, pools = nextPools)
    if (next.overlapsBackup(changed))
        throw DisplayIssue("Выберите другой резерв перед сменой основного сервера.")
    return next
}
