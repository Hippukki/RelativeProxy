// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CheckboxDefaults
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp

/** Закреплённый сервер должен остаться доступным, в том числе внутри выбранной страны. */
internal fun List<ConnectionRecord>.supportsExit(pin: String?, country: String?): Boolean =
    (pin == null && country == null) ||
        any { (pin == null || it.id == pin) && (country == null || it.country == country) }

/**
 * Отметки живут в черновике, независимо от фильтра и видимых строк. Отмена возвращает null.
 * Состав возвращается в исходном порядке подключений без недоступных узлов.
 */
internal suspend fun Client.choosePoolMembers(
    settings: ClientSettings,
    available: List<ConnectionRecord>,
    initial: List<String>,
    pin: String?,
    country: String?,
): List<String>? {
    val allowed = available.mapTo(hashSetOf()) { it.id }
    val start = initial.filterTo(linkedSetOf()) { it in allowed }
    val unavailable = initial.size - start.size
    var selected by mutableStateOf<Set<String>>(start)
    var query by mutableStateOf("")
    var selectedOnly by mutableStateOf(false)
    val accepted =
        sheets.show(
            "Выбор серверов",
            "Готово",
            cancel = true,
            secure = true,
            scrollContent = false,
            commit = {
                if (selected.isEmpty()) throw DisplayIssue("Выберите хотя бы один сервер.")
                true
            },
        ) {
            val list = rememberLazyListState()
            val sources = remember { settings.subscriptions.associate { it.id to it.name } }
            val matches = matchingServers(settings, available, query)
            val chosen = remember(selected) { available.filter { it.id in selected } }
            val filtered =
                remember(matches, selected) { matches.orEmpty().filter { it.id in selected } }
            val rows = if (selectedOnly) filtered else matches.orEmpty()
            SearchInput(query, "Сервер, страна или источник") {
                query = it
                list.requestScrollToItem(0)
            }
            Segments(
                listOf("Все · ${matches.orEmpty().size}", "Выбрано · ${filtered.size}"),
                if (selectedOnly) 1 else 0,
            ) {
                selectedOnly = it == 1
                list.requestScrollToItem(0)
            }
            if (matches == null) LinearProgressIndicator(Modifier.fillMaxWidth())
            LazyColumn(Modifier.fillMaxWidth().weight(1f), state = list) {
                if (unavailable > 0)
                    item {
                        Notice("После подтверждения из группы уйдут недоступные серверы · $unavailable.", Amber)
                    }
                if (matches != null && rows.isEmpty())
                    item {
                        Caption(
                            when {
                                available.isEmpty() -> "Нет доступных серверов. Проверьте подписки."
                                query.isNotBlank() -> "Совпадений нет. Измените запрос."
                                else -> "Откройте «Все», чтобы выбрать серверы."
                            },
                            Modifier.padding(vertical = 12.dp),
                        )
                    }
                items(rows, key = { it.id }) { server ->
                    val checked = server.id in selected
                    Row(
                        Modifier.fillMaxWidth()
                            .toggleable(checked, role = Role.Checkbox) {
                                selected = if (it) selected + server.id else selected - server.id
                            }
                            .padding(vertical = 10.dp, horizontal = 5.dp),
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        CountryFlag(server.country)
                        Column(Modifier.weight(1f)) {
                            Title(server.name, size = 14)
                            Caption(
                                listOfNotNull(
                                        sources[server.source] ?: "Свой профиль",
                                        countryName(server.country),
                                        server.server.description,
                                    )
                                    .joinToString(" · "),
                                size = 12,
                            )
                        }
                        Checkbox(
                            checked,
                            onCheckedChange = null,
                            colors = CheckboxDefaults.colors(
                                checkedColor = Mint,
                                uncheckedColor = Soft,
                                checkmarkColor = Deep,
                            ),
                        )
                    }
                    DividerLine()
                }
            }
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Caption("Выбрано ${selected.size} из ${available.size}", tone = Mint)
                when {
                    chosen.isEmpty() -> Caption("Выберите хотя бы один сервер.", tone = Amber)
                    !chosen.supportsExit(pin, country) ->
                        Caption("В группе потребуется выбрать новый выход.", tone = Amber)
                    chosen.any { it.server.isProxy } ->
                        Caption("Прокси могут расходовать платный пакет.", tone = Amber)
                }
            }
        }
    if (!accepted) return null
    if (selected == start && unavailable == 0) return initial
    return available.mapNotNull { it.id.takeIf(selected::contains) }
}
