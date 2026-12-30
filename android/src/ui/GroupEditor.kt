// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * Черновик собирает независимые условия и назначения. Единая проверка также используется быстрым
 * выбором.
 */
internal suspend fun Client.editGroup(original: RouteGroup? = null): Boolean {
    val before = data
    val fallback = original?.id == ExitRoute.DEFAULT
    var appearance by mutableStateOf(GroupChoice(original?.groupIcon, original?.groupColor))
    val available = before.eligible().associateBy { it.id }
    val conditions =
        if (fallback) null
        else
            withContext(Dispatchers.IO) {
                GroupConditions(original, catalogs.directory, ServiceCatalog.read(before.catalog))
            }
    val options = available.map { it.key to before.display(it.value) }
    var target by
        mutableStateOf(
            original?.let { it.target + (it.ref?.let { ref -> "/$ref" } ?: "") } ?: "active"
        )
    var failure by
        mutableStateOf(
            original?.let { it.failure + (it.backup?.let { ref -> "/$ref" } ?: "") } ?: "stop"
        )
    var paused by mutableStateOf(original?.paused ?: false)
    var draftPool by mutableStateOf<ServerPool?>(null)
    val recovery =
        listOf(
            "stop" to "Только выбранные серверы, затем остановка",
            "immediate" to "Немедленная остановка при обрыве",
            "direct" to "При отказе идти напрямую",
        ) + options.map { "backup/" + it.first to "Резерв · " + it.second }
    val label =
        when {
            fallback -> "Остальной трафик"
            original == null -> "Новый маршрут"
            else -> "Изменить маршрут"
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
                throw DisplayIssue("Укажите уникальное название маршрута.")
            val always = conditions?.alwaysDirect == true
            val destination = if (always) "direct" else target.substringBefore('/')
            val ref = if (always) null else target.substringAfter('/', "").ifEmpty { null }
            val mode = if (destination == "direct") "stop" else failure.substringBefore('/')
            val backup = if (mode == "backup") failure.substringAfter('/') else null
            if (destination == "profile" && ref !in available)
                throw DisplayIssue("Выберите доступный профиль.")
            if (backup != null && backup !in available)
                throw DisplayIssue("Выберите доступный резерв.")
            val pool = draftPool?.takeIf { it.id == ref && destination == "pool" }
            val pools =
                if (pool == null) before.pools
                else before.pools.filterNot { it.id == pool.id } + pool
            if (destination == "pool" && pools.none { it.id == ref })
                throw DisplayIssue("Проверьте группу серверов.")
            val group =
                RouteGroup(
                    title,
                    conditions?.members().orEmpty(),
                    original?.id ?: newId(),
                    destination,
                    ref,
                    mode,
                    backup,
                    !always && paused,
                    always,
                    appearance.icon,
                    appearance.color,
                )
            // При смене только оформления сохраняем режим подключения, порядок условий и выпуск каталога.
            val styled = original?.copy(groupIcon = appearance.icon, groupColor = appearance.color)
            val onlyStyle =
                styled != null && styled != original && pools == before.pools &&
                    styled.items.toSet() == group.items.toSet() && styled.copy(items = group.items) == group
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
                    single = onlyStyle && before.single,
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
        AppearanceButton(conditions, appearance) { appearance = it }
        if (conditions != null) Conditions(conditions)
        val locked = conditions?.alwaysDirect == true
        val targets =
            remember(draftPool) {
                val all = (listOfNotNull(draftPool) + before.pools).distinctBy { it.id }
                listOf(
                    "direct" to "Напрямую",
                    "active" to ("Активный профиль · " + (before.current?.name ?: "не выбран")),
                    "new" to "Новая группа серверов",
                ) +
                    all.map { "pool/" + it.id to "Группа · " + it.name } +
                    options.map { "profile/" + it.first to it.second }
            }
        Picker(
            "Через что подключаться",
            if (locked) "Напрямую"
            else targets.find { it.first == target }?.second ?: "Выберите доступный выход",
            enabled = !locked,
        ) {
            launch {
                when (val choice = sheets.choose("Назначение", targets, target)) {
                    null -> Unit
                    "new" ->
                        editPool(before, null, conditions?.name.orEmpty())?.let {
                            draftPool = it
                            target = "pool/" + it.id
                        }
                    else -> target = choice
                }
            }
        }
        if (!locked && target.startsWith("pool/")) {
            val id = target.substringAfter('/')
            val selected = draftPool?.takeIf { it.id == id } ?: before.pools.find { it.id == id }
            if (selected != null)
                CardGroup(background = Field) {
                    Entry(
                        "Изменить группу серверов",
                        selected.name + " · " + selected.members.size,
                        R.drawable.ic_layers,
                        Sky,
                    ) {
                        launch { editPool(before, selected)?.let { draftPool = it } }
                    }
                }
        }
        if (!locked && target != "direct") {
            Picker(
                "Если выход недоступен",
                recovery.find { it.first == failure }?.second ?: "Выберите резерв",
            ) {
                launch { sheets.choose("При отказе", recovery, failure)?.let { failure = it } }
            }
        }
        val impact =
            when {
                locked || target == "direct" -> "Будет виден IP обычной сети."
                failure == "direct" -> "При отказе изменится видимый IP."
                failure.startsWith("backup/") &&
                    available[failure.substringAfter('/')]?.server?.isProxy == true ->
                    "При сбое будет расходоваться пакет резервного прокси."
                else -> "Передача может прерваться при смене сервера."
            }
        Notice(impact, Amber)
        if (!locked) SwitchRow("Приостановить передачу по этому правилу", paused) { paused = it }
    }
}
