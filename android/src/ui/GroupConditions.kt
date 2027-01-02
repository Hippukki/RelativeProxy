// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp

/**
 * Один механизм отметок для каталога, программ, серверов и импорта. Фильтр не сбрасывает скрытые
 * пункты.
 */
internal suspend fun Client.chooseMany(
    title: String,
    options: List<Pair<String, String>>,
    initial: Collection<String>,
    details: (suspend (String) -> Unit)? = null,
): List<String>? {
    var query by mutableStateOf("")
    var selected by mutableStateOf(initial.toSet())
    var selectedOnly by mutableStateOf(false)
    val accepted =
        sheets.show(title, "Готово", cancel = true, secure = true, fullScreen = true) {
            SearchInput(query, "Поиск") { query = it }
            val filtered =
                remember(query) {
                    val needle = query.trim()
                    if (needle.isEmpty()) options
                    else options.filter { (key, name) ->
                        name.contains(needle, true) || key.contains(needle, true)
                    }
                }
            val matches =
                if (selectedOnly)
                    remember(filtered, selected) { filtered.filter { it.first in selected } }
                else filtered
            Segments(
                listOf("Все · ${filtered.size}", "Выбрано · ${selected.size}"),
                if (selectedOnly) 1 else 0,
            ) { selectedOnly = it == 1 }
            if (matches.isEmpty())
                Caption(
                    if (selectedOnly && selected.isEmpty()) "Пока ничего не выбрано"
                    else "Совпадений нет"
                )
            LazyColumn(Modifier.fillMaxWidth().weight(1f)) {
                items(matches, key = { it.first }) { (key, name) ->
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Box(Modifier.weight(1f)) {
                            SwitchRow(
                                name.substringBefore('\n'),
                                key in selected,
                                name.substringAfter('\n', ""),
                            ) {
                                selected = if (it) selected + key else selected - key
                            }
                        }
                        if (details != null)
                            IconAction(R.drawable.ic_info, "Состав · $name") {
                                launch { details(key) }
                            }
                    }
                    DividerLine()
                }
            }
        }
    return if (accepted) options.map { it.first }.filter { it in selected } else null
}

/** Не потерять временно удалённые с телефона пакеты при редактировании остального списка. */
internal fun Client.applications(
    initial: Collection<String> = emptyList()
): List<Pair<String, String>> =
    (installed.keys + initial)
        .distinct()
        .filter { it != context.packageName }
        .sortedBy { installed[it]?.lowercase() ?: it }
        .map { it to ((installed[it] ?: "Не установлено") + "\n" + it) }

/**
 * Черновик условий. До подтверждения сохраняет также отсутствующие приложения и правила Windows.
 *
 * @property group Исходное правило или null для новой группы.
 * @property directory Текущий выпуск поиска.
 * @property catalog Закреплённые условия, с которыми открыт редактор.
 */
internal class GroupConditions(
    private val group: RouteGroup?,
    val directory: CatalogDirectory,
    val catalog: ServiceCatalog,
) {
    private val original = group?.items.orEmpty()

    /** Взять значения определённого типа из исходной группы. */
    private fun names(kind: String) = original.filter { it.kind == kind }.map { it.name }

    var name by mutableStateOf(group?.name.orEmpty())
    var services by mutableStateOf(names("service"))
    var applications by mutableStateOf(names("android"))
    var windows by mutableStateOf(names("windows"))
    var domains by
        mutableStateOf(
            (names("domain") + names("full").map { "full:$it" } + names("tld").map { "tld:$it" })
                .joinToString("\n")
        )
    val applicationsOnly = group?.alwaysDirect == true
    var query by mutableStateOf("")
    var showDomains by mutableStateOf(domains.isNotBlank())

    /** Перенести только состав группы. Отмена вложенной панели не изменяет родительский черновик. */
    fun copyMembersFrom(source: GroupConditions) {
        services = source.services
        applications = source.applications
        windows = source.windows
        domains = source.domains
        showDomains = source.showDomains
    }

    /** Сохранить исходные условия другой платформы и ранее добавленные доменные зоны. */
    fun editCopy() = GroupConditions(group, directory, catalog).also { it.copyMembersFrom(this) }

    /** Собрать и проверить итоговые условия перед сравнением маршрутов. */
    fun members(): List<RouteMember> {
        val sites =
            try {
                domains
                    .lineSequence()
                    .map(String::trim)
                    .filter(String::isNotEmpty)
                    .map {
                        when {
                            it.startsWith("full:") ->
                                RouteMember("full", domain(it.removePrefix("full:")))
                            it.startsWith("tld:") && it.removePrefix("tld:") in names("tld") ->
                                RouteMember("tld", it.removePrefix("tld:"))
                            else -> RouteMember("domain", domain(it))
                        }
                    }
                    .toList()
            } catch (_: Exception) {
                throw DisplayIssue("Проверьте домены. Укажите по одному сайту в строке.")
            }
        if (applicationsOnly && (sites.isNotEmpty() || services.isNotEmpty()))
            throw DisplayIssue("Правило «Всегда напрямую» действует только для приложений.")
        val items =
            services.map { RouteMember("service", it) } +
                sites +
                applications.map { RouteMember("android", it) } +
                windows.map { RouteMember("windows", it) }
        if (items.isEmpty()) throw DisplayIssue("Добавьте сервис, домен или приложение.")
        return items.distinct()
    }
}

/** Краткое описание состава и переход к выбору без потери настроек подключения. */
@Composable
internal fun Client.Conditions(fields: GroupConditions) =
    with(fields) {
        val labels = remember(directory, catalog) { directory.choices(catalog).toMap() }
        val parts =
            remember(labels, services, domains, applications, windows, installed) {
                mapOf(
                        ConditionKind.Services to services.map { labels[it] ?: it },
                        ConditionKind.Domains to domains.lineSequence().filter { it.isNotBlank() }.toList(),
                        ConditionKind.Apps to applications.map { installed[it] ?: it },
                        ConditionKind.Windows to windows,
                    )
                    .filterValues { it.isNotEmpty() }
            }
        CardGroup(background = Field) {
            Row(
                Modifier.fillMaxWidth()
                    .clickable(role = Role.Button) { launch { editMembers(fields) } }
                    .padding(12.dp),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(5.dp)) {
                    Title(if (applicationsOnly) "Приложения" else "Сервисы, домены и приложения", size = 14)
                    if (parts.isEmpty()) Caption("Добавить условия", tone = Mint)
                    else ConditionStrip(parts)
                }
                Symbol(R.drawable.ic_chev, Hint, 15)
            }
        }
    }

/** Применять изменения вложенной формы только после проверки всех типов условий. */
private suspend fun Client.editMembers(fields: GroupConditions) {
    val copy = fields.editCopy()
    val accepted =
        sheets.show(
            "Состав группы",
            "Готово",
            cancel = true,
            secure = true,
            fullScreen = true,
            scrollContent = true,
            commit = {
                copy.members()
                true
            },
        ) {
            MemberFields(copy)
        }
    if (accepted) fields.copyMembersFrom(copy)
}

/** Поиск по идентификатору и названию набора. Выбор сохраняется при смене запроса. */
@Composable
private fun Client.ServiceSearch(fields: GroupConditions) =
    with(fields) {
        val options = remember(directory, catalog) { directory.choices(catalog) }
        val labels = remember(options) { options.toMap() }
        var expanded by rememberSaveable { mutableStateOf(query.isNotEmpty()) }
        Heading("Сервисы") {
            Action(if (expanded) "Свернуть" else "Все сервисы", flat = true) {
                expanded = !expanded
            }
        }
        // Менять состав списка после обработки фокуса, вне текущей раскладки поля.
        var focused by remember { mutableStateOf(false) }
        LaunchedEffect(focused) { if (focused) expanded = true }
        Box(Modifier.onFocusChanged { focused = it.hasFocus }) {
            SearchInput(query, "Поиск сервиса") {
                query = it
                expanded = true
            }
        }
        if (expanded) {
            val matches =
                remember(options, query) {
                    val needle = query.trim()
                    options.filter { (id, label) ->
                        label.contains(needle, true) || id.contains(needle, true)
                    }
                }
            if (matches.isEmpty()) Caption("Совпадений нет")
            else
                CardGroup(background = Field) {
                    LazyColumn(Modifier.fillMaxWidth().heightIn(max = 244.dp)) {
                        items(matches, key = { it.first }) { (key, label) ->
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Box(Modifier.weight(1f)) {
                                    SwitchRow(label, key in services) {
                                        services = if (it) services + key else services - key
                                    }
                                }
                                IconAction(R.drawable.ic_info, "Состав · $label") {
                                    launch {
                                        sheets.info("Состав набора", directory.describe(key, catalog))
                                    }
                                }
                            }
                        }
                    }
                }
        }
        if (services.isNotEmpty()) {
            val names = remember(services, labels) { services.map { labels[it] ?: it } }
            CardGroup(background = Field) {
                RouteValues("Выбрано", names, R.drawable.ic_route_services)
            }
        }
    }

/** Редактировать сайты и приложения с сохранением отсутствующих пакетов и имён программ Windows. */
@Composable
private fun Client.MemberFields(fields: GroupConditions) =
    with(fields) {
        if (!applicationsOnly) {
            ServiceSearch(fields)
            if (showDomains) {
                Input(
                    "Домены",
                    domains,
                    "По одному в строке",
                    lines = 3,
                    limit = 65536,
                ) {
                    domains = it
                }
                Caption("example.org включает поддомены. Для точного совпадения укажите full:example.org.")
            } else Action("Свои домены", icon = R.drawable.ic_globe) { showDomains = true }
        }
        Action("Выбрать приложения", icon = R.drawable.ic_route_phone) {
            launch {
                chooseMany("Приложения Android", applications(applications), applications)
                    ?.let { applications = it }
            }
        }
        if (applications.isNotEmpty()) {
            val names =
                remember(applications, installed) {
                    applications.map { installed[it] ?: "$it (не установлено)" }
                }
            CardGroup(background = Field) {
                RouteValues("Приложения Android", names, R.drawable.ic_route_phone)
            }
        }
        if (windows.isNotEmpty()) {
            Notice(
                "Сопоставьте программы Windows с приложениями на телефоне. Без сопоставления условие не работает на Android.",
                Amber,
            )
            if (windows.size > 4)
                Picker("Программы Windows · ${windows.size}", "Выбрать программу") {
                    launch {
                        val options = windows.map { it to it }
                        sheets.choose("Программа Windows", options)?.let { mapProgram(fields, it) }
                    }
                }
            else
                windows.forEach { exe ->
                    Picker("Программа Windows", "Сопоставить $exe") {
                        launch { mapProgram(fields, exe) }
                    }
                }
        }
    }

/** Заменить одну программу только при явном выборе приложения на телефоне. */
private suspend fun Client.mapProgram(fields: GroupConditions, exe: String) {
    val selected = sheets.choose("Вместо $exe", applications()) ?: return
    fields.applications = (fields.applications + selected).distinct()
    fields.windows = fields.windows - exe
}
