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
    var appearance by mutableStateOf(GroupChoice(original?.groupIcon, original?.groupColor))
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
        fullScreen = true,
        scrollContent = true,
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
                    groupIcon = appearance.icon,
                    groupColor = appearance.color,
                )
            // При смене только оформления сохраняем режим подключения, порядок условий и выпуск каталога.
            val styled = original?.copy(groupIcon = appearance.icon, groupColor = appearance.color)
            val onlyStyle =
                styled != null && styled != original && pools == before.pools &&
                    styled.items.toSet() == group.items.toSet() &&
                    styled.copy(items = group.items) == group.copy(paused = styled.paused)
            val edited = if (onlyStyle) requireNotNull(styled) else group
            val next =
                before.copy(
                    pools = pools,
                    groups =
                        when {
                            fallback -> before.groups
                            original == null -> before.groups + group
                            else -> before.groups.map { if (it.id == group.id) edited else it }
                        },
                    rest = if (fallback) edited else before.rest,
                )
            if (next.overlapsBackup(group))
                throw DisplayIssue("Укажите резерв, отличный от основного выхода.")
            val pinned =
                if (onlyStyle || conditions == null) next.catalog
                else withContext(Dispatchers.Default) { conditions.directory.pin(next) }
            reviewRoutes(next.copy(catalog = pinned), group.id)
        },
    ) {
        if (conditions != null)
            Input("Название группы", conditions.name, "Например, Видео", limit = 80) {
                conditions.name = it
            }
        else Caption("Это правило действует, если для сайта и приложения нет отдельного маршрута.")
        AppearanceButton(conditions, appearance) { appearance = it }
        if (conditions != null) Conditions(conditions)
        when {
            original?.disabled == true ->
                Notice("Группа отключена. Включить её можно в меню группы.", Amber)
            original?.paused == true && !fallback ->
                Notice("Трафик заблокирован. Снять блокировку можно в меню группы.", Amber)
            original?.paused == true ->
                Notice("После подтверждения выбранное подключение заменит блокировку остального трафика.", Amber)
        }
        if (fixed)
            Notice("Приложения остаются внутри системного VPN и всегда выходят напрямую. Правила сайтов для них не действуют.")
        else DestinationFields(destination, conditions?.name.orEmpty())
    }
}
