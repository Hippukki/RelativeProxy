// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import kotlin.coroutines.resume
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext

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
            val fallback = group.id == ExitRoute.DEFAULT
            val matches =
                remember(active, saved, group.id) {
                    saved != null && active?.sameConditions(saved, group.id) == true
                }
            val live = if (matches) status.decisionFor(client.applied, group.id)?.selected else null
            val detail = if (fallback) "Без отдельных правил" else client.members(group, catalog)
            client.RouteLine(
                group,
                detail,
                data.ruleLabel(group),
                live?.let { "Сейчас · " + activeExit(it, names) },
                more =
                    if (fallback) null
                    else {
                        { client.launch { client.routeMenu(group, catalog) } }
                    },
            ) {
                client.launch { client.editGroup(group) }
            }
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
                Action("Каталог", icon = R.drawable.ic_layers, flat = true) {
                    client.launch { client.showCatalog() }
                }
            }
            Spacer(Modifier.height(8.dp))
            if (groups.isEmpty())
                Caption("Нажмите «Добавить», чтобы выбрать сервисы с общим выходом.")
        }
        savedRoutes(groups)
        block {
            Heading("Особые правила") {
                Action("Исключения", icon = R.drawable.ic_shield, flat = true) {
                    client.launch { client.editExclusions() }
                }
            }
            Spacer(Modifier.height(8.dp))
            if (exceptions.isEmpty()) Caption("Нет отдельных исключений")
        }
        savedRoutes(exceptions)
        if (data.excludedApps.isNotEmpty())
            block {
                CardGroup {
                    Entry(
                        "Вне системного VPN",
                        data.excludedApps.joinToString { client.installed[it] ?: it },
                        R.drawable.ic_shield,
                        Amber,
                    ) {
                        client.launch { client.editExclusions() }
                    }
                }
                if (status.lockdown == true) Notice(status.exclusionNotice(), Rose)
            }
        block {
            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Action("Группы серверов", icon = R.drawable.ic_layers) {
                    client.launch { client.pools() }
                }
                Action("Проверить маршрут", icon = R.drawable.ic_search) {
                    client.launch { client.inspect() }
                }
            }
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
        CardGroup(background = Field) {
            Property("1 · Всегда напрямую", "Исключение для приложения")
            DividerLine()
            Property("2 · Самый точный домен", "Ручная запись важнее каталога")
            DividerLine()
            Property("3 · Приложение", "Если у сайта нет своего правила")
            DividerLine()
            Property("4 · Остальной трафик", "Общий маршрут")
        }
        Caption(
            "full:example.org охватывает только указанный хост. Обычная запись включает поддомены. Если приложение не распознано, защищённое соединение может быть остановлено."
        )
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
    sheets.show(group.name) {
        Caption(members(group, catalog))
        Caption(old.target(group), tone = Mint)
        if (!group.paused && !group.disabled) Caption(old.failure(group))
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
            Entry("Удалить", icon = R.drawable.ic_close, tone = Rose) {
                launch {
                    val draft = old.copy(groups = old.groups - group)
                    if (reviewRoutes(draft.copy(catalog = catalogs.directory.pin(draft))))
                        sheets.dismiss()
                }
            }
        }
    }
}

/** Импорт и изменения маршрутов используют одну проверку ядра в очереди службы. */
internal suspend fun Client.validate(plan: SessionPlan): Boolean =
    suspendCancellableCoroutine { continuation ->
        Tunnel.validatePlan(context, plan) { ok ->
            if (continuation.isActive) continuation.resume(ok)
        }
    }

/** Проверить перекрытия и назначение, а затем передать полностью проверенный черновик ядру. */
internal suspend fun Client.reviewRoutes(change: ClientSettings, focus: String? = null): Boolean {
    val before = data
    if (change.revision != before.revision)
        throw DisplayIssue("Настройки изменились. Откройте редактор заново.")
    if (change == before) return true
    var draft = change
    val catalog = ServiceCatalog.read(draft.catalog)
    var plan: SessionPlan
    while (true) {
        try {
            plan =
                withContext(Dispatchers.Default) {
                    if (draft.groups.any { it.disabled }) RuleIndex(draft.allGroups, catalog)
                    SessionPlan(draft)
                }
            break
        } catch (conflict: RuleConflict) {
            val note =
                if (conflict.first.services.isNotEmpty())
                    "Для общего адреса будет добавлено ручное исключение."
                else "Запись перейдёт в выбранную группу. Пустая группа удалится."
            val options =
                listOf(conflict.first, conflict.second).map {
                    it.group.id to ("Оставить в «" + it.group.name + "»")
                }
            val winner =
                sheets.choose(conflict.message.orEmpty() + "\n" + note, options) ?: return false
            draft = conflict.resolve(draft, winner)
        }
    }
    draft.allGroups
        .firstOrNull { !it.paused && draft.overlapsBackup(it) }
        ?.let {
            throw DisplayIssue(
                "В группе «${it.name}» резерв совпадает с основным выходом. Выберите другой сервер."
            )
        }
    val impact = withContext(Dispatchers.Default) { CatalogImpact.compare(before, draft) }
    val summary = routeChanges(before, plan, catalog, focus)
    val action = if (status.running) "Сохранить на следующий запуск" else "Применить"
    val result =
        sheets.show(
            "Перед применением",
            action,
            cancel = true,
            secure = true,
            commit = {
                if (!validate(plan))
                    throw DisplayIssue(
                        "Сетевой модуль отклонил изменения. Старые правила сохранены."
                    )
                save(plan.settings, deferred = true)
                undoRoutes = before
                if (
                    before.previousCatalog != null &&
                        plan.settings.catalog != before.catalog &&
                        plan.settings.previousCatalog == null
                ) {
                    runCatching {
                        withContext(Dispatchers.IO) {
                            catalogs.configure(dismiss = catalogs.directory.release.tag)
                        }
                    }
                        .onFailure { say("Сохранено. Не удалось скрыть предложение обновления.") }
                }
                true
            },
        ) {
            if (impact.details.isNotEmpty()) {
                if (impact.risks > 0) Notice("Проверьте смену выхода · ${impact.risks}", Amber)
                impact.summary.forEach { Caption(it, tone = Fore) }
                CardGroup(background = Field) {
                    Entry(
                        "Все изменения",
                        "Добавлено · ${impact.added}   Удалено · ${impact.removed}",
                        R.drawable.ic_doc,
                    ) {
                        launch {
                            sheets.info(
                                "Изменения каталога",
                                impact.details.joinToString("\n"),
                                true,
                            )
                        }
                    }
                }
            }
            Caption(summary.trim(), tone = Fore, size = 14)
        }
    return result
}

/** Найти изменения состава, назначения, общего набора серверов и каталога. */
private fun ClientSettings.changedGroups(before: ClientSettings, focus: String?): List<RouteGroup> {
    val previous = before.allGroups.associateBy { it.id }
    val previousPools = before.pools.associateBy { it.id }
    val changedPools = pools.filter { previousPools[it.id] != it }.map { it.id }.toSet()
    val catalogChanged = before.catalog != catalog
    if (catalogChanged) return allGroups
    return allGroups.filter { group ->
        group.id == focus ||
            previous[group.id] != group ||
            group.target == "pool" && group.ref in changedPools
    }
}

/** Составить краткий список последствий с отдельным предупреждением о переподключении. */
private fun Client.routeChanges(
    before: ClientSettings,
    plan: SessionPlan,
    catalog: ServiceCatalog,
    focus: String?,
): String = buildString {
    val draft = plan.settings
    append(exclusionChanges(before, draft))
    val routes = plan.routes.associateBy { it.id }
    for (group in draft.changedGroups(before, focus)) {
        append(groupChanges(group, routes[group.id], plan, catalog))
        appendLine()
    }
    val remaining = draft.groups.map { it.id }.toSet()
    for (old in before.groups) {
        if (old.id !in remaining)
            appendLine("Удаляется «${old.name}». Для записей будут действовать оставшиеся правила.")
    }
    if (Tunnel.state.running)
        append(
            "Текущая сессия останется без изменений. Новые правила вступят в силу при следующем подключении."
        )
    else append("Применится при подключении. Смена сервера может прервать уже открытую передачу.")
}

/** Пояснить исключения, платные выходы и невозможность подключения для одной группы. */
private fun Client.groupChanges(
    group: RouteGroup,
    route: ExitRoute?,
    plan: SessionPlan,
    catalog: ServiceCatalog,
): String = buildString {
    val draft = plan.settings
    val excluded = group.items.filter { it.kind == "android" && it.name in draft.excludedApps }
    if (excluded.isNotEmpty())
        appendLine(
            "Вне VPN, правило не действует · " +
                excluded.joinToString { installed[it.name] ?: it.name }
        )
    appendLine(group.name + " → " + draft.target(group))
    if (group.disabled) {
        appendLine("Группа отключена. Действуют остальные правила. Без совпадений — " + draft.target(draft.rest) + ".")
        return@buildString
    }
    if (group.paused) {
        appendLine("Передача остановлена. Другие правила и резерв не применяются.")
        return@buildString
    }
    appendLine(draft.failure(group))
    if (group.items.isNotEmpty()) appendLine("Состав · " + members(group, catalog))
    if (route == null) return@buildString
    if (group.target == "pool" && route.servers.isNotEmpty())
        appendLine("Разрешены · " + route.servers.joinToString { plan.describe(it) })
    if (route.servers.any { plan.servers.getValue(it).isProxy })
        appendLine("Может расходоваться платный пакет прокси.")
    if (route.servers.isEmpty() && !route.allowDirect)
        appendLine("Нет разрешённого выхода. Передача остановится.")
}
