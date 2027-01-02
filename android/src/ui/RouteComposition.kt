// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp

/**
 * Порядок и подписи условий общие для списка, подробностей и редактора.
 *
 * @property title Название раздела, которое также читает TalkBack.
 * @property icon Значок раздела в однострочной сводке.
 */
internal enum class ConditionKind(val title: String, val icon: Int) {
    Services("Сервисы", R.drawable.ic_route_services),
    Domains("Домены", R.drawable.ic_globe),
    Apps("Приложения", R.drawable.ic_route_phone),
    Windows("Программы Windows", R.drawable.ic_route_desktop),
}

/** Разделить условия по типу, сохранив точные адреса и несопоставленные программы Windows. */
internal fun RouteGroup.sections(
    catalog: ServiceCatalog,
    installed: Map<String, String>,
): Map<ConditionKind, List<String>> =
    items.groupBy(
        { item ->
            when (item.kind) {
                "service" -> ConditionKind.Services
                "android" -> ConditionKind.Apps
                "windows" -> ConditionKind.Windows
                else -> ConditionKind.Domains
            }
        },
        { item -> item.label(catalog, installed) },
    )

/** Оставить место для счётчиков даже при длинном названии сервиса. */
@Composable
internal fun ConditionStrip(parts: Map<ConditionKind, List<String>>) {
    val single = parts.entries.singleOrNull()
    if (single != null) {
        Row(
            horizontalArrangement = Arrangement.spacedBy(4.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Symbol(single.key.icon, Soft, 15, single.key.title)
            val values = single.value
            Caption(values.take(3).joinToString(), Modifier.weight(1f, fill = false), lines = 1)
            if (values.size > 3) Caption("+${values.size - 3}", lines = 1)
        }
        return
    }
    BoxWithConstraints(Modifier.fillMaxWidth()) {
        val spacious = maxWidth >= 200.dp * LocalDensity.current.fontScale && parts.size < 4
        Row(
            horizontalArrangement = Arrangement.spacedBy(if (spacious) 12.dp else 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            for (kind in ConditionKind.entries) {
                val values = parts[kind] ?: continue
                val named = spacious && kind == ConditionKind.Services
                Row(
                    if (named) Modifier.weight(1f, fill = false) else Modifier,
                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Symbol(kind.icon, if (kind == ConditionKind.Windows) Amber else Soft, 15, kind.title)
                    if (named) {
                        Caption(values.first(), Modifier.weight(1f, fill = false), lines = 1)
                        if (values.size > 1) Caption("+${values.size - 1}", lines = 1)
                    } else Caption(values.size.toString(), lines = 1)
                }
            }
        }
    }
}

/** Полный список с поиском не требует вывода тысяч строк в карточке. */
private suspend fun Client.showValues(title: String, values: List<String>) {
    var query by mutableStateOf("")
    sheets.show(title, "Готово", secure = true, scrollContent = false) {
        SearchInput(query, "Поиск") { query = it }
        val matches =
            remember(query) {
                val needle = query.trim()
                if (needle.isEmpty()) values else values.filter { it.contains(needle, true) }
            }
        if (matches.isEmpty()) Caption("Совпадений нет")
        key(query) {
            LazyColumn(Modifier.fillMaxWidth().weight(1f)) {
                items(matches) { name ->
                    Caption(name, Modifier.padding(vertical = 12.dp), tone = Fore)
                    DividerLine()
                }
            }
        }
    }
}

/** Подписать короткий набор полностью, а для длинного оставить переход к списку с поиском. */
@Composable
internal fun Client.RouteValues(title: String, values: List<String>, icon: Int) {
    val expanded = values.size > 4 || values.sumOf { it.length } > 160
    val link =
        if (expanded) Modifier.clickable(role = Role.Button) { launch { showValues(title, values) } }
        else Modifier
    Row(
        Modifier.fillMaxWidth().then(link).padding(12.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Symbol(icon, Sky, 18)
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
            Caption(if (expanded) "$title · ${values.size}" else title)
            Caption(
                if (expanded) values.take(4).joinToString() else values.joinToString(),
                tone = Fore,
                size = 14,
                lines = if (expanded) 2 else Int.MAX_VALUE,
            )
        }
        if (expanded) Symbol(R.drawable.ic_chev, Hint, 15)
    }
}

/** В подробностях и перед сохранением типы условий следуют в одинаковом порядке. */
@Composable
internal fun Client.ConditionRows(group: RouteGroup, catalog: ServiceCatalog) {
    val parts = remember(group, catalog, installed) { group.sections(catalog, installed) }
    ConditionKind.entries.filter { it in parts }.forEachIndexed { index, kind ->
        if (index > 0) DividerLine()
        RouteValues(kind.title, parts.getValue(kind), kind.icon)
    }
}

/** Показывать полный состав группы ниже основных действий и предупреждений. */
@Composable
internal fun Client.RouteSections(group: RouteGroup, catalog: ServiceCatalog) {
    if (group.items.isEmpty()) return
    Heading("Состав группы")
    CardGroup(background = Field) { ConditionRows(group, catalog) }
    if (group.items.any { it.kind == "windows" })
        Notice("Сопоставьте программы Windows с приложениями Android в редакторе группы.", Amber)
}
