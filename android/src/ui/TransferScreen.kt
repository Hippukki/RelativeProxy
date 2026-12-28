// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Длинные списки замен не создают тысячи полей или выпадающих меню. */
@Composable
internal fun Client.Mapping(
    entries: Map<String, String>,
    choices: List<Pair<String, String>>,
    mapping: MutableMap<String, String>,
) {
    val names = remember(choices) { choices.toMap() }
    val row: @Composable (String) -> Unit = { id ->
        val selected = mapping[id].orEmpty()
        Picker(entries.getValue(id), names[selected] ?: "Не найдено") {
            launch {
                val key = sheets.choose(entries.getValue(id), choices, selected) ?: return@launch
                if (key.isEmpty()) mapping.remove(id) else mapping[id] = key
            }
        }
    }
    if (entries.size <= 3) {
        for (id in entries.keys) key(id) { row(id) }
    } else {
        LazyColumn(
            Modifier.fillMaxWidth().heightIn(max = 270.dp),
            verticalArrangement = Arrangement.spacedBy(9.dp),
        ) {
            items(entries.keys.toList(), key = { it }) { row(it) }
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
            Notice(
                "Профилей с данными входа · ${settings.connections.size}. Отмена оставит настройки телефона без изменений."
            )
            if (settings.connections.isNotEmpty()) {
                CardGroup(background = Field) {
                    LazyColumn(Modifier.heightIn(max = 258.dp)) {
                        items(settings.connections, key = { it.id }) { server ->
                            Row(
                                Modifier.fillMaxWidth().padding(11.dp),
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                CountryFlag(server.country)
                                Column {
                                    Title(server.name, size = 14)
                                    val origin =
                                        settings.subscriptions
                                            .firstOrNull { it.id == server.source }
                                            ?.name ?: "Свой профиль"
                                    Caption(server.server.description + " · " + origin)
                                }
                            }
                        }
                    }
                }
            }
            if (settings.subscriptions.isNotEmpty()) {
                Heading("Доступ к подпискам")
                Caption(
                    "Без доступа к обновлению останутся только полученные серверы. Автообновление новых подписок выключено."
                )
                if (links.isEmpty()) Caption("Компьютер не передал ссылки обновления.")
                else
                    Picker(
                        "Сохранить ссылки обновления",
                        links
                            .filter { it.id in access }
                            .joinToString { it.name }
                            .ifEmpty { "Ссылки не выбраны" },
                    ) {
                        launch {
                            chooseMany("Сохранить доступ", links.map { it.id to it.name }, access)
                                ?.let { access = it }
                        }
                    }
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
                Heading("Маршруты")
                SwitchRow("Заменить правила телефона правилами компьютера", rules) { rules = it }
                Caption(
                    settings.allGroups.joinToString("\n") { it.name + " → " + settings.target(it) }
                )
                if (settings.single)
                    Caption("На компьютере выбран режим одного подключения. Группы сохранятся.")
                if (settings.catalog != null && settings.catalog != data.catalog)
                    Caption(
                        "Закреплённые адреса компьютера сохранятся независимо от версии V2Fly на телефоне."
                    )
                if (rules && draft.missing.isNotEmpty()) {
                    Notice(
                        "Без замены зависимые группы приостановятся. Прокси может расходовать платный пакет.",
                        Amber,
                    )
                    Mapping(
                        draft.missing,
                        listOf("" to "Приостановить зависимые группы") +
                            draft.local.eligible().map { it.id to draft.local.display(it) },
                        replacements,
                    )
                }
                if (rules && draft.applications.isNotEmpty()) {
                    Heading("Приложения")
                    Caption(
                        "Программы Windows без замены останутся неактивными. Отсутствующий пакет Android сможет совпасть после установки. Проверьте исключения банка."
                    )
                    Mapping(
                        draft.applications.associate { it.key to it.name },
                        listOf("" to "Оставить исходную запись") + applications(),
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

/** Показать итоговый состав, проверить его в ядре и атомарно сохранить подтверждённый перенос. */
private suspend fun Client.finishTransfer(draft: TransferDraft, next: ClientSettings): Boolean {
    val plan = SessionPlan(next)
    val summary = buildString {
        append("Новых подключений · " + (next.connections.size - draft.local.connections.size))
        append("\nНовых лимитов · " + (next.limits.size - draft.local.limits.size))
        append("\nСсылок для обновления выбрано · " + draft.access.size)
        append("\nАктивный профиль · " + (next.current?.name ?: "не выбран"))
        if (draft.replaceRules) {
            append(
                "\n\nТекущие группы и общий маршрут будут заменены. Системные исключения телефона сохранятся."
            )
            val catalog = ServiceCatalog.read(next.catalog)
            val versions = catalog.services.mapNotNull { it.release }.distinct()
            if (versions.isNotEmpty())
                append("\nВыпуски выбранных наборов · " + versions.joinToString())
            for (group in next.allGroups) {
                append("\n\n" + group.name + " → " + next.target(group))
                if (group.items.isNotEmpty()) append("\n" + members(group, catalog))
                append("\n" + next.failure(group))
                val route = plan.routes.find { it.id == group.id }
                if (route != null && route.servers.any { plan.servers.getValue(it).isProxy })
                    append("\nВозможен расход платного прокси.")
            }
        } else append("\nПравила телефона сохранятся.")
        append("\n\nПосле переноса устройства работают независимо.")
    }
    if (!sheets.confirm("Сохранить импорт?", summary, "Сохранить")) return false
    if (!validate(plan) || data.revision != draft.local.revision) {
        journal.warning("ImportRejected")
        throw DisplayIssue("Не удалось применить импорт. Проверьте настройки и повторите перенос.")
    }
    save(next)
    return true
}
