// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import java.text.DateFormat
import java.util.Date
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Локальный поиск по реальному плану. Страница или приложение при этом не открываются. */
internal suspend fun Client.inspect(
    sample: RouteGroup? = null,
    sampleCatalog: ServiceCatalog? = null,
) {
    val start = snapshot
    val initial = applied
    val plan =
        plan?.takeIf { it.settings.revision == initial.revision }
            ?: withContext(Dispatchers.Default) { SessionPlan(initial) }
    // В меню сохранённой группы пример может появиться раньше, чем сервис попадёт в VPN.
    val catalog = sampleCatalog ?: plan.catalog
    val first = sample?.items?.firstOrNull()
    var host by
        mutableStateOf(
            when (first?.kind) {
                "domain",
                "full" -> first.name
                "service" -> runCatching { catalog.get(first.name).sample }.getOrNull().orEmpty()
                else -> ""
            }
        )
    var app by mutableStateOf(first?.takeIf { it.kind == "android" }?.name)
    val examples = catalog.services.filter { it.sample != null }.take(4)
    sheets.show("Проверить маршрут", "Готово", secure = true) {
        Input("Сайт или адрес доставки", host, "Например, r1.googlevideo.com", limit = 2048) {
            host = it
        }
        FlowRow(horizontalArrangement = Arrangement.spacedBy(5.dp)) {
            examples.forEach { item ->
                SuggestionChip(
                    onClick = {
                        host = item.sample.orEmpty()
                        app = null
                    },
                    label = { Text(item.name, fontSize = 12.sp) },
                )
            }
        }
        Picker("Приложение", app?.let { installed[it] ?: it } ?: "Не выбрано") {
            launch {
                sheets
                    .choose(
                        "Приложение",
                        listOf("" to "Без приложения") + applications(),
                        app.orEmpty(),
                    )
                    ?.let {
                        app = it.ifBlank { null }
                    }
            }
        }
        val site = remember(host) { runCatching { domain(host.trim()) }.getOrNull() }
        when {
            start !== snapshot || initial.revision != applied.revision ->
                Notice("Назначения изменились. Откройте проверку заново.", Amber)
            app == null && host.isBlank() -> Caption("Укажите домен или приложение.")
            host.isNotBlank() && site == null -> Notice("Проверьте домен.", Amber)
            else -> {
                val state = status
                val match = plan.index.match(app, site)
                ResultCard(plan, match, app, state, future = false)
                if (pending) {
                    val future = savedPlan
                    if (future != null)
                        ResultCard(future, future.index.match(app, site), app, state, future = true)
                }
                if (state.running) {
                    var updated by remember { mutableIntStateOf(0) }
                    val last =
                        remember(site, app, state, updated) { Tunnel.tracker?.last(site, app) }
                    Heading(
                        "Последний ответ",
                        trailing = {
                            IconAction(R.drawable.ic_refresh, "Обновить наблюдения") { updated++ }
                        },
                    )
                    Caption(
                        when {
                            app in initial.excludedApps -> "Исключённые приложения не наблюдаются."
                            last == null -> "Нет подходящих наблюдений."
                            else ->
                                DateFormat.getDateTimeInstance().format(Date(last.time * 1000)) +
                                    " · " +
                                    (plan.groupsById[last.group]?.name ?: "Прежняя группа") +
                                    " → " +
                                    plan.describe(last.exit)
                        }
                    )
                }
                if (
                    !pending &&
                        app !in initial.excludedApps &&
                        (!initial.single || match.group.alwaysDirect)
                ) {
                    Action("Изменить правило", Modifier.fillMaxWidth(), R.drawable.ic_edit) {
                        launch { if (editGroup(match.group)) sheets.dismiss() }
                    }
                }
            }
        }
        Caption(
            "Сайт не открывается. Оценка исключает служебный расход. Собственный DNS, скрытое имя сервера и повторное использование соединения могут мешать распознаванию.",
            size = 12,
        )
    }
}

/** Отделить результат работающего сеанса от прогноза по новым правилам. */
@Composable
private fun Client.ResultCard(
    plan: SessionPlan,
    match: RuleMatch,
    appId: String?,
    state: Status,
    future: Boolean,
) {
    val settings = plan.settings
    val real = state.running && !future
    val heading = if (future) "ПОСЛЕ ПЕРЕПОДКЛЮЧЕНИЯ" else if (real) "СЕЙЧАС" else "ПРОГНОЗ"
    val tone = if (future) Sky else Mint
    if (appId in settings.excludedApps) {
        Notice(
            "$heading · Вне системного VPN. " +
                state.exclusionNotice() +
                " Расход вне VPN не учитывается.",
            if (state.lockdown == true) Rose else tone,
        )
        return
    }
    val route = plan.routes.first { it.id == match.group.id }
    val decision =
        if (real) state.decisionFor(settings, route.id)
        else
            key(plan, state.capped, state.unavailable) {
                val restrictions by
                    produceState<TrafficRestrictions?>(null) {
                        value =
                            withContext(Dispatchers.IO) {
                                Vault.traffic(context).restrictions(settings)
                            }
                    }
                restrictions?.let { plan.forecast(route, it, System.currentTimeMillis() / 1000) }
            }
    CardGroup(background = Field) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Caption("$heading  /  " + match.group.name, tone = tone, size = 12)
            if (decision == null || decision.pending) {
                Caption("Ждём подтверждения выхода.")
                return@Column
            }
            val id = decision.selected
            val multi = !real && decision.alternatives.isNotEmpty()
            val server = settings.connections.find { it.id == id }
            val country =
                if (real)
                    state.checks[id]
                        ?.takeIf { it.available }
                        ?.country
                        ?.let { Status(countryCode = it).countryWithFlag }
                else null
            val output =
                when {
                    multi -> settings.target(match.group)
                    country != null && server != null ->
                        (if (server.server.isProxy) "Прокси" else "VPN") + " · " + country
                    else -> plan.describe(id)
                }
            Title(output, size = 17, color = if (id == ExitRoute.BLOCK) Rose else Fore)
            if (country != null && server != null)
                Caption(server.name + " · " + server.server.description)
            Caption(match.reason() + " " + settings.stopReason(decision))
            if (decision.alternatives.isNotEmpty())
                Caption(
                    "Другие выходы · " + decision.alternatives.joinToString { plan.describe(it) }
                )
            val mixed =
                multi && route.servers.map { plan.servers.getValue(it).isProxy }.distinct().size > 1
            Caption(
                if (mixed)
                    "Расход на файл 1 ГБ составит 0 или около 1 ГБ в зависимости от выбранного выхода."
                else plan.estimate(id),
                tone = if (mixed || server?.server?.isProxy == true) Amber else tone,
            )
        }
    }
}
