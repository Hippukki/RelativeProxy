// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier

/** Редактор общей группы доступен из условия маршрута и из самостоятельного списка. */
internal suspend fun Client.editPool(
    settings: ClientSettings,
    source: ServerPool?,
    suggestion: String = "",
): ServerPool? {
    val available = settings.eligible()
    val options = available.map { it.id to settings.display(it) }
    val shared = settings.allGroups.filter { it.target == "pool" && it.ref == source?.id }
    var name by mutableStateOf(source?.name ?: suggestion)
    var members by mutableStateOf(source?.members.orEmpty())
    var pin by mutableStateOf(source?.pin)
    var country by mutableStateOf(source?.country)
    var result: ServerPool? = null
    val accepted =
        sheets.show(
            "Группа серверов",
            "Готово",
            cancel = true,
            secure = true,
            commit = {
                val title = name.trim()
                if (
                    title.isBlank() ||
                        !isSafeText(title) ||
                        settings.pools.any { it.id != source?.id && it.name.equals(title, true) }
                )
                    throw DisplayIssue("Укажите уникальное название группы серверов.")
                val allowed = available.filter { it.id in members }
                if (allowed.isEmpty()) throw DisplayIssue("Отметьте хотя бы один доступный сервер.")
                if (
                    pin != null &&
                        allowed.none {
                            it.id == pin && (country == null || it.country == country)
                        } || country != null && allowed.none { it.country == country }
                )
                    throw DisplayIssue("Закрепление недоступно. Укажите замену вручную.")
                result = ServerPool(title, members, source?.id ?: newId(), pin, country)
                true
            },
        ) {
            Input("Название группы серверов", name, "Например, Европа", limit = 80) { name = it }
            if (shared.isNotEmpty())
                Notice("Изменения затронут " + shared.joinToString { it.name }, Amber)
            val candidates =
                remember(members) {
                    val ids = members.toHashSet()
                    available.filter { it.id in ids }
                }
            val names = remember(members) { candidates.associate { it.id to it.name } }
            Picker(
                "Разрешённые серверы",
                members.joinToString { names[it] ?: "Недоступен" }.ifEmpty { "Выбрать серверы" },
            ) {
                launch { chooseMany("Разрешённые серверы", options, members)?.let { members = it } }
            }
            val choice = pin?.let { "server/$it" } ?: country?.let { "country/$it" } ?: "auto"
            val choices =
                remember(candidates) {
                    listOf("auto" to "Автовыбор") +
                        candidates
                            .mapNotNull { it.country }
                            .distinct()
                            .map { code ->
                                "country/$code" to
                                    ("Только " + (Status(countryCode = code).country ?: code))
                            } +
                        candidates.map {
                            "server/" + it.id to "Закрепить · " + settings.display(it)
                        }
                }
            Picker(
                "Выбор выхода",
                choices.find { it.first == choice }?.second ?: "Закрепление недоступно",
            ) {
                launch {
                    sheets.choose("Выбор выхода", choices, choice)?.let { value ->
                        if (value == choice) return@let
                        pin = value.takeIf { it.startsWith("server/") }?.substringAfter('/')
                        country = value.takeIf { it.startsWith("country/") }?.substringAfter('/')
                    }
                }
            }
            if (pin != null && country != null)
                Caption("Сохраняется ограничение по стране · " + (countryName(country) ?: country))
            val proxies = candidates.count { it.server.isProxy }
            val kind =
                when {
                    candidates.isEmpty() -> "Серверы не выбраны"
                    proxies == 0 -> "VPN"
                    proxies == candidates.size -> "Прокси"
                    else -> "VPN и прокси"
                }
            Caption(kind)
            if (
                candidates.any {
                    it.server.isProxy &&
                        (pin == null || it.id == pin) &&
                        (country == null || it.country == country)
                }
            )
                Notice("Выбранные прокси могут расходовать платный пакет.", Amber)
        }
    return result.takeIf { accepted }
}

/** Показать общие назначения до правки и исключить удаление используемого пула. */
internal suspend fun Client.pools() {
    suspend fun edit(current: ServerPool?) {
        val before = data
        val pool = editPool(before, current) ?: return
        reviewRoutes(before.copy(pools = before.pools.filterNot { it.id == pool.id } + pool))
    }
    sheets.show("Группы серверов", secure = true) {
        Action("Создать группу серверов", Modifier.fillMaxWidth(), R.drawable.ic_plus, primary = true) {
            launch { edit(null) }
        }
        CardGroup(background = Field) {
            data.pools.forEachIndexed { index, pool ->
                if (index != 0) DividerLine()
                val uses = data.allGroups.filter { it.target == "pool" && it.ref == pool.id }
                Entry(
                    pool.name,
                    "Серверов · " +
                        pool.members.size +
                        "   " +
                        uses.joinToString { it.name }.ifEmpty { "Пока нет назначений" },
                    R.drawable.ic_layers,
                    Sky,
                ) {
                    launch { edit(pool) }
                }
                if (uses.isEmpty())
                    Action("Удалить", tone = Rose, flat = true) {
                        launch {
                            val before = data
                            if (
                                sheets.confirm(
                                    "Удалить «${pool.name}»?",
                                    "Подключения сохранятся.",
                                    "Удалить",
                                )
                            )
                                save(before.copy(pools = before.pools - pool), deferred = true)
                        }
                    }
            }
        }
    }
}
