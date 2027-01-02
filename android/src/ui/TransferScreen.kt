// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.items
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Одно назначение можно оставить без замены. Ключи не зависят от совпадений имён. */
@Composable
private fun Client.TransferChoice(
    id: String,
    name: String,
    choices: List<Pair<String, String>>,
    labels: Map<String, String>,
    mapping: MutableMap<String, String>,
) {
    val selected = mapping[id].orEmpty()
    Picker(name, labels[selected] ?: "Не найдено") {
        launch {
            val key = sheets.choose(name, choices, selected) ?: return@launch
            if (key.isEmpty()) mapping.remove(id) else mapping[id] = key
        }
    }
}

/** Небольшой список остаётся в форме. Для длинного списка отмена откатывает только этот шаг. */
@Composable
private fun Client.TransferMapping(
    title: String,
    entries: Map<String, String>,
    choices: List<Pair<String, String>>,
    mapping: MutableMap<String, String>,
) {
    val labels = remember(choices) { choices.toMap() }
    if (entries.size <= 3) {
        for ((id, name) in entries)
            key(id) { TransferChoice(id, name, choices, labels, mapping) }
        return
    }
    CardGroup(background = Field) {
        Entry(title, "Сопоставлено ${mapping.size} из ${entries.size}", R.drawable.ic_layers, Sky) {
            launch {
                var query by mutableStateOf("")
                val draft = mapping.toList().toMutableStateMap()
                val position = LazyListState()
                val accepted =
                    sheets.show(title, "Готово", cancel = true, secure = true, fullScreen = true) {
                        SearchInput(query, "Поиск") {
                            query = it
                            position.requestScrollToItem(0)
                        }
                        val matches =
                            remember(query) {
                                entries.keys.filter { entries.getValue(it).contains(query.trim(), true) }
                            }
                        Caption("Сопоставлено ${draft.size} из ${entries.size}", tone = Mint)
                        if (matches.isEmpty()) Caption("Совпадений нет")
                        LazyColumn(
                            Modifier.fillMaxWidth().weight(1f),
                            state = position,
                            verticalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            items(matches, key = { it }) { id ->
                                TransferChoice(id, entries.getValue(id), choices, labels, draft)
                            }
                        }
                    }
                if (accepted) {
                    mapping.clear()
                    mapping.putAll(draft)
                }
            }
        }
    }
}

/** Список с поиском показывает ограничения рядом с профилем, без реквизитов и личных ссылок. */
private suspend fun Client.transferProfiles(settings: ClientSettings) {
    val sources = settings.subscriptions.associate { it.id to it.name }
    val limits = settings.limits.associateBy { it.profile }
    var query by mutableStateOf("")
    val position = LazyListState()
    sheets.show("Подключения с ПК", "Готово", secure = true, fullScreen = true) {
        SearchInput(query, "Сервер, страна или источник") {
            query = it
            position.requestScrollToItem(0)
        }
        val matches = matchingServers(settings, settings.connections, query)
        if (matches == null) Caption("Подготавливаем список…")
        else if (matches.isEmpty()) Caption("Совпадений нет")
        LazyColumn(Modifier.fillMaxWidth().weight(1f), state = position) {
            items(matches.orEmpty(), key = { it.id }) { server ->
                Row(
                    Modifier.fillMaxWidth().padding(vertical = 12.dp),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    CountryFlag(server.country)
                    Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Title(server.name, size = 14)
                        val origin = sources[server.source] ?: "Свой профиль"
                        Caption(server.server.description + " · " + origin)
                        limits[server.id]?.let { limit ->
                            Caption(
                                "Лимит · ${TrafficDates.format(limit.bytes)} с ${limit.day}-го числа. " +
                                    "Предупреждение при ${limit.warn}%. " +
                                    if (limit.stop) "Когда пакет закончится, прокси остановится."
                                    else "Прокси продолжит работать и после исчерпания пакета.",
                                tone = Amber,
                            )
                        }
                    }
                }
                DividerLine()
            }
        }
    }
}

/** До назначения замен показывать именно присланные маршруты. Итоговые решения появятся позже. */
private suspend fun Client.transferRoutes(settings: ClientSettings) {
    val original = settings.bindSavedRoutes()
    sheets.show("Маршруты с ПК", "Готово", secure = true, fullScreen = true) {
        LazyColumn(
            Modifier.fillMaxSize(),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            item { Caption("После сопоставления серверов и приложений проверьте итоговые маршруты.") }
            items(original.allGroups, key = { it.id }) { group ->
                CardGroup(background = Field) {
                    Property(group.name, original.target(group))
                    if (group.disabled) Caption("Группа отключена", Modifier.padding(12.dp), Amber)
                }
            }
        }
    }
}

/** До последнего подтверждения ни профиль, ни ссылка, ни правила не попадают в Vault. */
internal suspend fun Client.reviewTransfer(incoming: TransferBundle) {
    requireIdle()
    val draft = TransferDraft(data, incoming, installed.keys)
    val settings = incoming.data
    var access by mutableStateOf(emptyList<String>())
    var limits by mutableStateOf(false)
    var rules by mutableStateOf(false)
    val replacements = mutableStateMapOf<String, String>()
    val mapped = draft.mapped.toList().toMutableStateMap()
    val links = settings.subscriptions.filter { it.url != null }
    val accepted =
        sheets.show(
            if (incoming.legacy) "Импорт с ПК · RP1" else "Импорт с ПК · RP2",
            "Проверить",
            cancel = true,
            secure = true,
            fullScreen = true,
            scrollContent = true,
            commit = {
                requireIdle()
                if (settings.connections.isEmpty() && !rules)
                    throw DisplayIssue(
                        "Для переноса только правил подтвердите замену или нажмите «Отмена»."
                    )
                draft.useLimits = limits
                draft.replaceRules = rules
                draft.access.clear()
                draft.access.addAll(access)
                draft.replacements.clear()
                draft.mapped.clear()
                if (rules) {
                    draft.replacements.putAll(replacements)
                    draft.mapped.putAll(mapped)
                }
                val next =
                    try {
                        withContext(Dispatchers.Default) { draft.preview() }
                    } catch (conflict: RuleConflict) {
                        throw DisplayIssue(
                            "Противоречие при сопоставлении. " +
                                conflict.message +
                                " Выберите другое приложение."
                        )
                    }
                finishTransfer(draft, next)
            },
        ) {
            Caption("Проверьте состав переноса. Отмена оставит настройки телефона без изменений.")
            CardGroup(background = Field) {
                if (settings.connections.isNotEmpty())
                    Entry(
                        "Подключения · ${settings.connections.size}",
                        "Профили с данными входа · Подписок ${settings.subscriptions.size}",
                        R.drawable.ic_box,
                        Sky,
                    ) {
                        launch { transferProfiles(settings) }
                    }
                if (incoming.rules) {
                    if (settings.connections.isNotEmpty()) DividerLine()
                    Entry(
                        "Маршруты с ПК",
                        "Общий маршрут и группы · ${settings.groups.size}",
                        R.drawable.ic_router,
                        Sky,
                    ) {
                        launch { transferRoutes(settings) }
                    }
                }
            }
            if (settings.subscriptions.isNotEmpty()) {
                Heading("Доступ к подпискам")
                if (links.isEmpty()) Caption("Компьютер не передал ссылки обновления.")
                else
                    Picker(
                        "Сохранить ссылки обновления",
                        when (access.size) {
                            0 -> "Ссылки не выбраны"
                            1 -> links.first { it.id == access.single() }.name
                            else -> "Выбрано ${access.size} из ${links.size}"
                        },
                    ) {
                        launch {
                            chooseMany("Сохранить доступ", links.map { it.id to it.name }, access)
                                ?.let { access = it }
                        }
                    }
                Caption(
                    "Без ссылки останутся только полученные серверы. Автообновление новых подписок выключено."
                )
            }
            if (settings.limits.isNotEmpty())
                SwitchRow(
                    "Добавить новые лимиты · " + settings.limits.size,
                    limits,
                    "Текущие ограничения и история телефона сохранятся. Расход компьютера не переносится.",
                ) {
                    limits = it
                }
            if (incoming.rules) {
                Heading("Правила телефона")
                SwitchRow(
                    "Заменить правила телефона правилами компьютера",
                    rules,
                    "Замена затронет группы и общий маршрут. Системные исключения телефона сохранятся.",
                ) {
                    rules = it
                }
                if (settings.catalog != null && settings.catalog != draft.local.catalog)
                    Caption(
                        "При замене правил закреплённые адреса компьютера сохранятся независимо от версии V2Fly на телефоне."
                    )
                if (rules && draft.missing.isNotEmpty()) {
                    Heading("Пропущенные серверы")
                    Notice(
                        "Без замены зависимые группы приостановятся. Прокси может расходовать платный пакет.",
                        Amber,
                    )
                    val choices =
                        remember(draft) {
                            listOf("" to "Приостановить зависимые группы") +
                                draft.local.eligible().map { it.id to draft.local.display(it) }
                        }
                    TransferMapping("Замены серверов", draft.missing, choices, replacements)
                }
                if (rules && draft.applications.isNotEmpty()) {
                    Heading("Приложения")
                    Notice(
                        "Программы Windows без замены останутся неактивными. Отсутствующий пакет Android сможет совпасть после установки. Проверьте исключения банка.",
                        Amber,
                    )
                    TransferMapping(
                        "Сопоставить приложения",
                        remember(draft) { draft.applications.associate { it.key to it.name } },
                        remember(installed) { listOf("" to "Оставить исходную запись") + applications() },
                        mapped,
                    )
                }
            }
        }
    if (accepted) {
        checks.clear()
        undoRoutes = null
        go(Section.Home)
        journal.info("ImportComplete")
        say("Импорт завершён.")
    }
}

/** Считать добавления по результату объединения. Повторный импорт не создаёт дубликатов. */
@Composable
private fun TransferSummary(draft: TransferDraft, next: ClientSettings) {
    val added = next.connections.size - draft.local.connections.size
    val limits = next.limits.size - draft.local.limits.size
    val sources = next.subscriptions.size - draft.local.subscriptions.size
    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Heading("Будет добавлено")
        CardGroup(background = Field) {
            Property("Подключения", added.toString())
            if (draft.incoming.data.subscriptions.isNotEmpty()) {
                DividerLine()
                Property("Новые подписки", sources.toString())
                DividerLine()
                Property(
                    "Ссылки обновления",
                    if (draft.access.isEmpty()) "Не выбраны" else "Выбрано · ${draft.access.size}",
                )
            }
            DividerLine()
            Property("Новые лимиты", limits.toString())
        }
        Caption("Текущие лимиты и история телефона сохранятся. Расход компьютера не переносится.")
        Heading("Правила телефона")
        CardGroup(background = Field) {
            Property(
                "Группы",
                when {
                    !draft.replaceRules -> "Сохранить"
                    next.groups.isEmpty() -> "Очистить список"
                    else -> "Заменить на ${next.groups.size} с ПК"
                },
                if (draft.replaceRules) Amber else Fore,
            )
            DividerLine()
            Property("Остальной трафик", next.target(next.rest))
            DividerLine()
            Property("Системные исключения", "Сохранить")
        }
        if (draft.replaceRules)
            Notice("Текущие группы и общий маршрут будут заменены.", Amber)
        else Caption("Правила телефона сохранятся.")
        Caption("После переноса устройства работают независимо.")
    }
}

/** Показать фактические назначения после сопоставления и атомарно сохранить проверенный план. */
private suspend fun Client.finishTransfer(draft: TransferDraft, next: ClientSettings): Boolean {
    val plan = withContext(Dispatchers.Default) { SessionPlan(next) }
    val routes = plan.routes.associateBy { it.id }
    val versions = plan.catalog.services.mapNotNull { it.release }.distinct()
    val unassigned = next.groups.sumOf { group -> group.items.count { it.kind == "windows" } }
    val confirmed =
        sheets.show(
            "Сохранить импорт?",
            "Сохранить",
            cancel = true,
            secure = true,
            fullScreen = true,
        ) {
            LazyColumn(
                Modifier.fillMaxSize(),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                item { TransferSummary(draft, next) }
                if (draft.replaceRules) {
                    if (plan.servers.values.any { it.isProxy })
                        item { Notice("Маршруты с ПК могут расходовать платный пакет прокси.", Amber) }
                    if (unassigned > 0)
                        item {
                            Notice("Неактивных правил Windows без сопоставления · $unassigned.", Amber)
                        }
                    if (versions.isNotEmpty())
                        item {
                            CardGroup(background = Field) {
                                RouteValues("Выпуски выбранных наборов", versions, R.drawable.ic_layers)
                            }
                        }
                    item { Heading("Итоговые маршруты") }
                    items(next.allGroups, key = { it.id }) { group ->
                        GroupReview(group, routes[group.id], plan)
                    }
                }
            }
        }
    if (!confirmed) return false
    requireIdle()
    if (!validate(plan) || data.revision != draft.local.revision) {
        journal.warning("ImportRejected")
        throw DisplayIssue("Не удалось применить импорт. Проверьте настройки и повторите перенос.")
    }
    save(next)
    return true
}
