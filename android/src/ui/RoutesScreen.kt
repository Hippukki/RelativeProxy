// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** Сохранённое направление и реально действующий выбор ядра показываются отдельно. */
@Composable
internal fun RoutesScreen(client: Client) {
    val scroll = rememberLazyListState()
    val data = client.data
    val saved = client.savedPlan
    // При изменении условий можно сразу показать сохранённые строки с тем же каталогом.
    // До готовности нового индекса не подписываем их выходами предыдущей редакции.
    val catalog =
        saved?.catalog ?: client.plan?.takeIf { it.settings.catalog == data.catalog }?.catalog
    if (catalog == null) {
        LinearProgressIndicator(Modifier.fillMaxWidth())
        return
    }
    val active = client.plan?.takeIf { it.settings.revision == client.snapshot?.revision }
    val status = client.status
    val names =
        remember(client.applied.revision) {
            client.applied.connections.associate { it.id to it.name }
        }
    val (exceptions, groups) = remember(data.revision) { data.groups.partition { it.alwaysDirect } }
    fun LazyListScope.savedRoutes(list: List<RouteGroup>) {
        routeRows(list) { group ->
            val matches =
                remember(active, saved, group.id) {
                    saved != null && active?.sameConditions(saved, group.id) == true
                }
            val decision = if (matches) status.decisionFor(client.applied, group.id) else null
            client.SavedRoute(
                group,
                catalog,
                remember(data.revision, group) { data.ruleLabel(group) },
                decision,
                names,
            )
        }
    }
    LazyColumn(
        Modifier.fillMaxSize(),
        state = scroll,
        contentPadding = PaddingValues(17.dp, 6.dp, 17.dp, 20.dp),
    ) {
        if (client.pending)
            item {
                PendingChanges(client)
                Spacer(Modifier.height(12.dp))
            }
        savedRoutes(listOf(data.rest))
        block {
            Heading("Группы сервисов") {
                Action("Каталог", icon = R.drawable.ic_route_services, flat = true) {
                    client.launch { client.showCatalog() }
                }
            }
            Spacer(Modifier.height(8.dp))
            if (groups.isEmpty())
                Caption("Нажмите «+» вверху, чтобы выбрать сервисы с общим выходом.")
        }
        savedRoutes(groups)
        if (exceptions.isNotEmpty()) {
            block { Heading("Всегда напрямую") }
            savedRoutes(exceptions)
        }
        if (status.lockdown == true &&
            (data.excludedApps.isNotEmpty() || client.applied.excludedApps.isNotEmpty())
        ) {
            block { Notice(status.exclusionNotice(), Rose) }
        }
        serverPoolRows(data) { pool -> client.launch { client.managePool(pool) } }
        block {
            Action("Порядок правил", icon = R.drawable.ic_info, flat = true) {
                client.launch { client.priority() }
            }
            client.undoRoutes?.let { old ->
                Action(
                    "Отменить последнее изменение",
                    Modifier.fillMaxWidth(),
                    R.drawable.ic_refresh,
                ) {
                    client.launch {
                        client.reviewRoutes(
                            data.copy(
                                groups = old.groups,
                                rest = old.rest,
                                pools = old.pools,
                                catalog = old.catalog,
                                previousCatalog = old.previousCatalog,
                                excludedApps = old.excludedApps,
                            )
                        )
                    }
                }
            }
        }
    }
}

/** Показать назначение, значки условий и действующий выход без многострочных перечней. */
@Composable
private fun Client.SavedRoute(
    group: RouteGroup,
    catalog: ServiceCatalog,
    label: RouteLabel,
    decision: RouteDecision?,
    names: Map<String, String>,
) {
    val fallback = group.id == ExitRoute.DEFAULT
    val current = decision?.takeUnless { it.pending }?.selected
    val now =
        when {
            current != null -> "Сейчас · " + activeExit(current, names)
            decision?.pending == true -> "Проверяем выход"
            else -> null
        }
    val detail =
        when {
            group.paused || group.disabled || group.alwaysDirect || label.failed -> true
            group.target == "direct" -> !fallback && current != ExitRoute.DIRECT
            group.target == "profile" -> current != group.ref || names[current] != label.detail
            else -> true
        }
    val largeText = LocalDensity.current.fontScale > 1.22f
    Row(
        Modifier.fillMaxWidth()
            .clickable(role = Role.Button) { launch { editGroup(group) } }
            .padding(start = 12.dp, end = if (fallback) 13.dp else 2.dp, top = 10.dp, bottom = 10.dp),
        horizontalArrangement = Arrangement.spacedBy(9.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        GroupBadge(remember(group) { groupStyles.resolve(group) })
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    group.name,
                    Modifier.weight(1f),
                    fontWeight = FontWeight.Bold,
                    fontSize = 15.sp,
                    lineHeight = 20.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                if (!largeText) Caption(label.title, Modifier.padding(start = 6.dp), label.accent, lines = 1)
            }
            if (largeText) Caption(label.title, tone = label.accent, lines = 1)
            if (fallback) Caption("Если правило не найдено", lines = 1)
            else {
                val parts = remember(group, catalog, installed) { group.sections(catalog, installed) }
                ConditionStrip(parts)
            }
            if (detail || now != null)
                Row(
                    Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    if (detail)
                        Caption(
                            label.detail,
                            Modifier.weight(1f),
                            tone = if (label.failed) Amber else Soft,
                            size = 12,
                            lines = 1,
                        )
                    if (now != null)
                        Caption(
                            now,
                            if (detail) Modifier.weight(1.25f, fill = false) else Modifier,
                            tone = if (current == ExitRoute.BLOCK) Rose else Fore,
                            size = 12,
                            lines = 1,
                        )
                }
        }
        if (fallback) Symbol(R.drawable.ic_chev, Hint, 15)
        else IconAction(R.drawable.ic_dots, "Действия · ${group.name}") {
            launch { routeMenu(group, catalog) }
        }
    }
}

/** В пустом разделе заголовок поясняет, какую группу создаёт кнопка. */
internal fun LazyListScope.serverPoolRows(data: ClientSettings, edit: (ServerPool?) -> Unit) {
    if (data.pools.isNotEmpty()) {
        block("pools/title") { Heading("Группы серверов") }
        items(data.pools, key = { "pool/" + it.id }, contentType = { "pool" }) { pool ->
            val detail =
                remember(data.revision, pool) {
                    val uses = data.allGroups.filter { it.target == "pool" && it.ref == pool.id }
                    val assignment =
                        when (uses.size) {
                            0 -> "Нет назначений"
                            1 -> "Для «${uses.first().name}»"
                            else -> "Назначений · ${uses.size}"
                        }
                    "Серверов · ${pool.members.size}   $assignment"
                }
            CardGroup(Modifier.padding(top = 6.dp)) {
                Row(
                    Modifier.fillMaxWidth()
                        .clickable(role = Role.Button) { edit(pool) }
                        .padding(12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    Tile(R.drawable.ic_layers, Sky)
                    Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                        Text(
                            pool.name,
                            fontWeight = FontWeight.Bold,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                        Caption(detail, lines = 1)
                    }
                    Symbol(R.drawable.ic_chev, Hint, 15)
                }
            }
        }
    }
    block("pools/new") {
        if (data.pools.isEmpty()) Heading("Группы серверов") { AddServerPool { edit(null) } }
        else AddServerPool { edit(null) }
    }
}

@Composable
private fun AddServerPool(onAdd: () -> Unit) {
    Action(
        "Добавить группу",
        Modifier.semantics {
            contentDescription = "Добавить группу серверов"
            role = Role.Button
        },
        icon = R.drawable.ic_plus,
        flat = true,
        action = onAdd,
    )
}

/** Определить подпись выхода по снимку действующего сеанса. */
private fun activeExit(id: String, names: Map<String, String>): String =
    when (id) {
        ExitRoute.BLOCK -> "Остановлено"
        ExitRoute.DIRECT -> "Напрямую"
        else -> names[id] ?: "Сервер изменился"
    }

/** Пояснить порядок разрешения противоречий на примере адреса и приложения. */
private suspend fun Client.priority() {
    sheets.show("Порядок правил") {
        Caption("Если подходят несколько правил, действует первое из списка.")
        CardGroup(background = Field) {
            Property("1 · Всегда напрямую", "Исключение для приложения")
            DividerLine()
            Property("2 · Самый точный домен", "Ручная запись важнее каталога")
            DividerLine()
            Property("3 · Приложение", "Если у сайта нет своего правила")
            DividerLine()
            Property("4 · Остальной трафик", "Общий маршрут")
        }
        Caption("Например, example.org охватывает и поддомены. Для одного адреса укажите full:example.org.")
        Caption("Если приложение не распознано, защищённое соединение может быть остановлено.")
        Notice("Системные исключения Android обходят все четыре правила. Их можно изменить в настройках.")
        Action("Проверить маршрут", Modifier.fillMaxWidth(), R.drawable.ic_search) {
            launch { inspect() }
        }
    }
}

/** Предложить действия над одной группой и проверить актуальность черновика. */
private suspend fun Client.routeMenu(group: RouteGroup, catalog: ServiceCatalog) {
    val old = data
    suspend fun applyState(updated: RouteGroup) {
        val next = old.copy(groups = old.groups.map { if (it.id == group.id) updated else it })
        if (reviewRoutes(next, group.id)) sheets.dismiss()
    }
    sheets.show(group.name, secure = true) {
        val active = plan?.takeIf { it.settings.revision == snapshot?.revision }
        val saved = savedPlan?.takeIf { it.settings.revision == old.revision }
        val same = remember(active, saved) { saved != null && active?.sameConditions(saved, group.id) == true }
        val decision = if (same) status.decisionFor(applied, group.id) else null
        CardGroup(background = Field) {
            Property(if (status.running) "По правилу" else "Прогноз", old.target(group), Mint)
            if (active != null && decision != null) {
                DividerLine()
                Property(
                    "Сейчас",
                    if (decision.pending) "Проверяем выход" else active.describe(decision.selected),
                    if (decision.selected == ExitRoute.BLOCK && !decision.pending) Rose else Fore,
                )
            }
        }
        if (group.disabled) Notice("Группа отключена. Действуют остальные правила.", Amber)
        else if (!group.paused) Caption(old.failure(group))
        CardGroup(background = Field) {
            Entry("Изменить назначение", icon = R.drawable.ic_edit) {
                sheets.dismiss()
                launch { editGroup(group) }
            }
            if (!group.alwaysDirect && !group.disabled && !group.paused) {
                DividerLine()
                Entry("Сменить сервер", "Только для этой группы", R.drawable.ic_router, Sky) {
                    sheets.dismiss()
                    launch { quickServer(group.id) }
                }
            }
            DividerLine()
            Entry("Проверить маршрут", icon = R.drawable.ic_search) {
                sheets.dismiss()
                launch { inspect(group, catalog) }
            }
            if (!group.alwaysDirect) {
                DividerLine()
                when {
                    group.disabled ->
                        Entry("Включить группу", icon = R.drawable.ic_power) {
                            launch { applyState(group.copy(disabled = false)) }
                        }
                    group.paused ->
                        Entry("Снять блокировку", icon = R.drawable.ic_play) {
                            launch { applyState(group.copy(paused = false)) }
                        }
                    else -> {
                        Entry(
                            "Отключить группу",
                            "Будут действовать остальные правила, включая «Остальной трафик».",
                            R.drawable.ic_power,
                        ) {
                            launch { applyState(group.copy(disabled = true)) }
                        }
                        DividerLine()
                        Entry(
                            "Заблокировать трафик",
                            "Остановить передачу для этой группы даже при исправном подключении.",
                            R.drawable.ic_shield,
                            Rose,
                        ) {
                            launch { applyState(group.copy(paused = true)) }
                        }
                    }
                }
            }
            DividerLine()
            Entry("Удалить группу", icon = R.drawable.ic_close, tone = Rose) {
                launch {
                    val draft = old.copy(groups = old.groups - group)
                    if (reviewRoutes(draft.copy(catalog = catalogs.directory.pin(draft))))
                        sheets.dismiss()
                }
            }
        }
        RouteSections(group, catalog)
    }
}
