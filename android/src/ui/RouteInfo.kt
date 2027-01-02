// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import java.time.LocalDate
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Открытая карточка следует решениям рабочей сессии даже при переключении резерва. */
internal suspend fun Client.routeInfo(id: String) {
    val original = snapshot
    val active = applied
    val plan =
        plan?.takeIf { it.settings.revision == active.revision }
            ?: withContext(Dispatchers.Default) { SessionPlan(active) }
    val group = plan.groupsById[id] ?: return
    sheets.show(group.name, secure = true, fullScreen = true, scrollContent = true) {
        val state = status
        val current =
            original === snapshot &&
                (original != null || applied.revision == plan.settings.revision)
        val decision = if (current) state.decisionFor(plan.settings, id) else null
        val output = decision?.takeUnless { it.pending }?.selected
        val reading = state.checks[output]
        val destination = plan.settings.connections.find { it.id == output }
        val saved = savedPlan
        val same = remember(plan, saved, id) { saved != null && plan.sameConditions(saved, id) }
        val editable = data.allGroups.find { it.id == id }
        val limit = plan.settings.limits.find { it.profile == (decision?.limitedProfile ?: output) }
        val blocked = output == ExitRoute.BLOCK || reading?.available == false || group.paused
        if (group.items.isEmpty()) Caption("Для сайтов и приложений без отдельного правила.")
        if (!current) Notice("Сеанс изменился. Откройте карточку заново.", Amber)
        else
            CardGroup(background = Field) {
                Property(
                    if (state.running) "По правилу" else "Прогноз",
                    plan.settings.target(group),
                )
                if (state.running) {
                    DividerLine()
                    Property(
                        "Сейчас",
                        output?.let(plan::describe) ?: "Проверяем выход",
                        if (blocked) Rose else Fore,
                    )
                }
                if (decision != null) {
                    DividerLine()
                    Property(
                        "Причина",
                        if (output == ExitRoute.BLOCK) plan.settings.stopReason(decision)
                        else decision.reason,
                        if (blocked) Amber else Mint,
                    )
                }
                DividerLine()
                TodayForGroup(this@routeInfo, group.id)
                if (reading != null) {
                    DividerLine()
                    ReadingProperties(reading)
                }
            }
        if (group.backup != null && output == group.backup) Notice("Выбран резервный выход.", Amber)
        if (!group.paused) Caption(plan.settings.failure(group))
        if (pending)
            Notice(
                if (saved != null && !same)
                    "Состав группы изменился. Здесь показан действующий сеанс. Сохранённые правила доступны в «Маршрутах»."
                else "Здесь показан действующий сеанс. Редактор откроет сохранённые настройки.",
                Amber,
            )
        CardGroup(background = Field) {
            if (
                current &&
                    same &&
                    editable != null &&
                    !editable.alwaysDirect &&
                    id != ExitRoute.DEFAULT &&
                    !editable.disabled &&
                    !editable.paused
            ) {
                Entry("Сменить сервер", "Только для этой группы", R.drawable.ic_router, Sky) {
                    launch { if (quickServer(id)) sheets.dismiss() }
                }
                DividerLine()
            }
            Entry("Проверить маршрут", "Прогноз и текущий выход", R.drawable.ic_search) {
                launch { inspect(group, plan.catalog) }
            }
            if (current && same && editable != null) {
                DividerLine()
                Entry("Изменить назначение", "Условия, серверы и резерв", R.drawable.ic_settings) {
                    launch { if (editGroup(editable)) sheets.dismiss() }
                }
            }
            if (blocked && limit == null) {
                DividerLine()
                Entry("Проверить подключения", icon = R.drawable.ic_signal, tone = Amber) {
                    sheets.dismiss()
                    go(Section.Profiles)
                }
            }
            if (limit != null || destination != null || output == ExitRoute.DIRECT) {
                DividerLine()
                Entry("Лимиты и расход", "Статистика профиля", R.drawable.ic_stats, Amber) {
                    sheets.dismiss()
                    if (limit != null)
                        openPackage(TrafficPeriod(limit, LocalDate.now(), plan.settings.revision))
                    else {
                        trafficDirection =
                            if (destination == null) "direct"
                            else if (destination.server.isProxy) "proxy" else "vpn"
                        trafficProfile = destination?.id
                        openedPeriod = null
                        go(Section.Traffic)
                    }
                }
            }
            DividerLine()
            Entry("Все маршруты", icon = R.drawable.ic_router) {
                sheets.dismiss()
                go(Section.Routes)
            }
        }
        RouteSections(group, plan.catalog)
    }
}

/** Быстрый выбор ограничен текущим назначением. Предпросмотр и проверка ядра общие с редактором. */
internal suspend fun Client.quickServer(id: String): Boolean {
    val before = data
    val group = before.groups.firstOrNull { it.id == id && !it.alwaysDirect } ?: return false
    val pool = before.pools.find { group.target == "pool" && it.id == group.ref }
    val members = pool?.members?.toHashSet().orEmpty()
    val candidates =
        before.eligible().filter {
            it.id != group.backup &&
                (pool == null ||
                    it.id in members && (pool.country == null || it.country == pool.country))
        }
    var selected by mutableStateOf(pool?.pin ?: before.planned(group)?.id)
    var query by mutableStateOf("")
    return sheets.show(
        "Выбор сервера",
        "Применить",
        cancel = true,
        secure = true,
        fullScreen = true,
        scrollContent = true,
        commit = {
            reviewRoutes(before.selectGroupServer(id, selected), id)
        },
    ) {
        Title(group.name, size = 16)
        if (pool != null) {
            Entry(
                "Автовыбор",
                pool.country?.let { "Только " + (countryName(it) ?: it) }
                    ?: "По задержке среди доступных",
                if (selected == null) R.drawable.ic_check else R.drawable.ic_signal,
            ) {
                selected = null
            }
        }
        if (candidates.size > 6) SearchInput(query, "Сервер или страна") { query = it }
        val visible = matchingServers(before, candidates, query)
        if (visible == null) LinearProgressIndicator(Modifier.fillMaxWidth())
        else if (visible.isEmpty()) Caption("Подходящих серверов нет")
        else
            CardGroup(background = Field) {
                LazyColumn(Modifier.heightIn(max = 332.dp)) {
                    items(visible, key = { it.id }) { server ->
                        if (server != visible.first()) DividerLine()
                        val reading = reading(server)
                        Row(
                            Modifier.fillMaxWidth()
                                .clickable { selected = server.id }
                                .padding(13.dp),
                            horizontalArrangement = Arrangement.spacedBy(9.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            CountryFlag(server.country)
                            Column(Modifier.weight(1f)) {
                                Title(server.name, size = 14)
                                Caption(server.server.description, size = 12, lines = 2)
                            }
                            if (reading?.available == true) DelayLabel(reading.milliseconds)
                            if (selected == server.id) Symbol(R.drawable.ic_check)
                        }
                    }
                }
            }
        val target = candidates.find { it.id == selected }
        Property(
            "После применения",
            when {
                target != null -> target.name
                selected != null -> "Сервер недоступен"
                pool != null -> "Автовыбор"
                else -> "Выберите сервер"
            },
            if (selected != null && target == null) Amber else Mint,
        )
        Caption("Изменится только эта группа. Общие правила других групп сохранятся.")
        if (target?.server?.isProxy == true) Notice("Будет расходоваться пакет прокси.", Amber)
    }
}
