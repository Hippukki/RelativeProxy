// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import kotlin.coroutines.resume
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext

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
    val catalog = withContext(Dispatchers.Default) { ServiceCatalog.read(draft.catalog) }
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
    val action = if (status.running) "Сохранить на следующий запуск" else "Применить"
    val result =
        sheets.show(
            "Перед применением",
            action,
            cancel = true,
            secure = true,
            scrollContent = false,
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
            RouteReview(before, plan, impact, focus)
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

/** Сравнить даже ещё не назначенные группы серверов. Длинные списки строятся по мере прокрутки. */
@Composable
private fun Client.RouteReview(
    before: ClientSettings,
    plan: SessionPlan,
    impact: CatalogImpact,
    focus: String?,
) {
    val draft = plan.settings
    val changed = remember(plan, focus) { draft.changedGroups(before, focus) }
    val routes = remember(plan) { plan.routes.associateBy { it.id } }
    val exclusions = remember(plan, installed, status.lockdown) { exclusionChanges(before, draft).trim() }
    val previousPools = remember(before) { before.pools.associateBy { it.id } }
    val updatedPools = remember(plan) { draft.pools.filter { it != previousPools[it.id] } }
    val removedPools = remember(plan) { before.pools.filterNot { old -> draft.pools.any { it.id == old.id } } }
    val removed = remember(plan) { before.groups.filterNot { old -> draft.groups.any { it.id == old.id } } }
    LazyColumn(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        item {
            Notice(
                if (status.running)
                    "Сейчас действуют прежние правила. Изменения вступят в силу при следующем подключении."
                else "Новые правила начнут действовать при подключении. Смена сервера может прервать передачу данных."
            )
        }
        if (exclusions.isNotEmpty()) item { Notice(exclusions, Amber) }
        if (impact.details.isNotEmpty()) {
            item {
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
            if (impact.risks > 0)
                item { Notice("Проверьте смену выхода · ${impact.risks}", Amber) }
            items(impact.summary) { Caption(it, tone = Fore) }
        }
        items(updatedPools) { pool ->
            CardGroup(background = Field) {
                val previous = previousPools[pool.id]
                if (previous != null) {
                    Property("Было", before.describePool(previous))
                    DividerLine()
                }
                Property(
                    if (previous == null) "Новая группа серверов" else "Станет",
                    draft.describePool(pool),
                    Mint,
                )
                DividerLine()
                RouteValues(
                    "Состав группы серверов",
                    remember(plan, pool) { pool.members.map { plan.describe(it) } },
                    R.drawable.ic_layers,
                )
            }
        }
        items(removedPools) { pool ->
            Notice("Удаляется группа серверов «${pool.name}». Подключения сохранятся.", Amber)
        }
        items(changed, key = { it.id }) { group ->
            GroupReview(group, routes[group.id], plan)
        }
        items(removed) { old ->
            Notice("Удаляется «${old.name}». Для её записей будут действовать оставшиеся правила.", Amber)
        }
    }
}

/** Показать условие, разрешённые выходы и последствия отказа рядом с названием группы. */
@Composable
internal fun Client.GroupReview(group: RouteGroup, route: ExitRoute?, plan: SessionPlan) {
    val draft = plan.settings
    val excluded =
        remember(group, draft.excludedApps, installed) {
            group.items
                .filter { it.kind == "android" && it.name in draft.excludedApps }
                .map { installed[it.name] ?: it.name }
        }
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Title(group.name, size = 16)
        if (excluded.isNotEmpty())
            Notice("Приложения вне VPN · ${excluded.joinToString()}. Правило на них не действует.", Amber)
        CardGroup(background = Field) {
            val target = draft.target(group)
            val tone = if (group.paused) Rose else Fore
            if (target.length <= 20) Property("Назначение", target, tone)
            else
                Column(
                    Modifier.fillMaxWidth().padding(12.dp),
                    verticalArrangement = Arrangement.spacedBy(3.dp),
                ) {
                    Caption("Назначение")
                    Title(target, size = 14, color = tone)
                }
            if (group.items.isNotEmpty()) {
                DividerLine()
                ConditionRows(group, plan.catalog)
            }
            if (group.target == "pool" && route != null && route.servers.isNotEmpty()) {
                DividerLine()
                RouteValues(
                    "Разрешённые выходы",
                    remember(plan, route) { route.servers.map { plan.describe(it) } },
                    R.drawable.ic_router,
                )
            }
        }
        when {
            group.disabled ->
                Notice(
                    "Группа отключена. Действуют остальные правила. Если совпадений нет, используется общий маршрут · " +
                        draft.target(draft.rest),
                    Amber,
                )
            group.paused -> Notice("Передача остановлена. Другие правила и резерв не применяются.", Rose)
            else -> {
                Caption(draft.failure(group))
                if (route != null && route.servers.any { plan.servers.getValue(it).isProxy })
                    Notice("Может расходоваться платный пакет прокси.", Amber)
                if (route != null && route.servers.isEmpty() && !route.allowDirect)
                    Notice("Нет разрешённого выхода. Передача остановится.", Rose)
            }
        }
    }
}
