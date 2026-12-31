// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.runtime.*
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Собрать правило с явным выходом, в том числе при переходе из карточки сервера. */
internal suspend fun Client.editGroup(
    original: RouteGroup? = null,
    suggestedServer: String? = null,
): Boolean {
    val before = data
    val fallback = original?.id == ExitRoute.DEFAULT
    val conditions =
        if (fallback) null
        else
            withContext(Dispatchers.IO) {
                GroupConditions(original, catalogs.directory, ServiceCatalog.read(before.catalog))
            }
    val fixed = original?.alwaysDirect == true
    val destination = RouteDestination(before, original, suggestedServer.takeUnless { fixed })
    val label =
        when {
            fallback -> "Остальной трафик"
            original == null -> "Новая группа"
            else -> "Изменить группу"
        }
    return sheets.show(
        label,
        "Проверить изменения",
        cancel = true,
        secure = true,
        commit = {
            val title = conditions?.name?.trim() ?: requireNotNull(original).name
            if (
                !fallback &&
                    (title.isBlank() ||
                        !isSafeText(title) ||
                        before.groups.any { it.id != original?.id && it.name.equals(title, true) })
            )
                throw DisplayIssue("Укажите уникальное название группы.")
            val members = conditions?.members().orEmpty()
            val ref = destination.reference()
            val pool = destination.pool?.takeIf { destination.mode == "pool" }
            val pools =
                if (pool == null || pool in before.pools) before.pools
                else before.pools.filterNot { it.id == pool.id } + pool
            val group =
                RouteGroup(
                    name = title,
                    items = members,
                    id = original?.id ?: newId(),
                    target = destination.mode,
                    ref = ref,
                    failure = if (destination.mode == "direct") "stop" else destination.failure,
                    backup = destination.backup(),
                    paused = !fallback && original?.paused == true,
                    alwaysDirect = fixed,
                    disabled = original?.disabled == true,
                    protectUnknownApp = original?.protectUnknownApp == true,
                )
            val next =
                before.copy(
                    pools = pools,
                    groups =
                        when {
                            fallback -> before.groups
                            original == null -> before.groups + group
                            else -> before.groups.map { if (it.id == group.id) group else it }
                        },
                    rest = if (fallback) group else before.rest,
                )
            if (next.overlapsBackup(group))
                throw DisplayIssue("Укажите резерв, отличный от основного выхода.")
            val pinned =
                if (conditions == null) next.catalog
                else withContext(Dispatchers.Default) { conditions.directory.pin(next) }
            reviewRoutes(next.copy(catalog = pinned), group.id)
        },
    ) {
        if (conditions != null) Conditions(conditions)
        when {
            original?.disabled == true ->
                Notice("Группа отключена. Включить её можно в меню группы.", Amber)
            original?.paused == true && !fallback ->
                Notice("Трафик заблокирован. Снять блокировку можно в меню группы.", Amber)
            original?.paused == true ->
                Notice("После подтверждения выбранное подключение заменит блокировку остального трафика.", Amber)
        }
        if (fixed) Caption("Для этих приложений сохранён приоритет прямого подключения.")
        else DestinationFields(destination, conditions?.name.orEmpty())
    }
}
