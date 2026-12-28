// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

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
    val accepted =
        sheets.show(title, "Готово", cancel = true, secure = true) {
            SearchInput(query, "Поиск") { query = it }
            val matches =
                remember(query) {
                    options.filter { (key, name) ->
                        name.contains(query.trim(), true) || key.contains(query.trim(), true)
                    }
                }
            Caption("Выбрано · " + selected.size + "   Найдено · " + matches.size, tone = Mint)
            LazyColumn(Modifier.fillMaxWidth().heightIn(max = 410.dp)) {
                items(matches, key = { it.first }) { (key, name) ->
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Box(Modifier.weight(1f)) {
                            SwitchRow(name, key in selected) {
                                selected = if (it) selected + key else selected - key
                            }
                        }
                        if (details != null)
                            IconAction(R.drawable.ic_info, "Состав · $name") {
                                launch { details(key) }
                            }
                    }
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
 * @param group Исходное правило или null для новой группы.
 * @property directory Текущий выпуск поиска.
 * @property catalog Закреплённые условия, с которыми открыт редактор.
 */
internal class GroupConditions(
    group: RouteGroup?,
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
    var alwaysDirect by mutableStateOf(group?.alwaysDirect == true)
    var showDomains by mutableStateOf(domains.isNotBlank())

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
        if (alwaysDirect && (sites.isNotEmpty() || services.isNotEmpty()))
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

/** Привязать средства выбора сервисов, приложений и доменов к одному черновику. */
@Composable
internal fun Client.Conditions(fields: GroupConditions) =
    with(fields) {
        Input("Название группы", name, "Например, Видео", limit = 80) { name = it }
        val options = remember(directory, catalog) { directory.choices(catalog) }
        val labels = remember(options) { options.toMap() }
        Heading("Сервисы") {
            Action("Все наборы", icon = R.drawable.ic_search, flat = true) {
                launch {
                    chooseMany("Сервисы", options, services) {
                            sheets.info("Состав набора", directory.describe(it, catalog))
                        }
                        ?.let { services = it }
                }
            }
        }
        val popular = remember(directory, catalog) { directory.shortcuts(catalog).take(6) }
        FlowRow(horizontalArrangement = Arrangement.spacedBy(7.dp)) {
            popular.forEach { (key, label) ->
                FilterChip(
                    selected = key in services,
                    onClick = {
                        services = if (key in services) services - key else services + key
                    },
                    label = { Text(label, fontSize = 12.sp) },
                )
            }
        }
        val extra = services.filter { key -> popular.none { it.first == key } }
        if (extra.isNotEmpty()) Caption(extra.joinToString { labels[it] ?: it }, tone = Mint)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Action("Приложения", icon = R.drawable.ic_home) {
                launch {
                    chooseMany("Приложения Android", applications(applications), applications)
                        ?.let { applications = it }
                }
            }
            Action("Свои домены", icon = R.drawable.ic_plus) { showDomains = true }
        }
        if (showDomains)
            Input(
                "Домены · full: для точного хоста",
                domains,
                "По одному в строке",
                lines = 3,
                limit = 65536,
            ) {
                domains = it
            }
        if (applications.isNotEmpty()) Caption(applications.joinToString { installed[it] ?: it })
        windows.forEach { exe ->
            Picker("Программа Windows", "Сопоставить $exe") {
                launch {
                    sheets.choose("Вместо $exe", applications())?.let {
                        applications = (applications + it).distinct()
                        windows = windows - exe
                    }
                }
            }
        }
        if (applications.isNotEmpty() || windows.isNotEmpty() || alwaysDirect) {
            SwitchRow("Всегда напрямую", alwaysDirect, "Для приложений, важнее доменов") {
                alwaysDirect = it
            }
        }
    }
