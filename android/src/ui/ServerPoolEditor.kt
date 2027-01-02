// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier

/**
 * Правка внутри маршрута изменяет только его черновик. При самостоятельном открытии проверка
 * изменений и удаление свободной группы доступны сразу, до закрытия редактора.
 */
internal suspend fun Client.editPool(
    settings: ClientSettings,
    source: ServerPool?,
    suggestion: String = "",
    standalone: Boolean = false,
): ServerPool? {
    if (source == null && settings.pools.size >= ClientSettings.MAX_GROUPS)
        throw DisplayIssue("Достигнут предел групп серверов. Удалите неиспользуемую группу.")
    val available = settings.eligible()
    val shared = settings.allGroups.filter { it.target == "pool" && it.ref == source?.id }
    var name by mutableStateOf(source?.name ?: suggestion)
    var members by mutableStateOf(source?.members.orEmpty())
    var pin by mutableStateOf(source?.pin)
    var country by mutableStateOf(source?.country)
    var result: ServerPool? = null
    val accepted =
        sheets.show(
            if (source == null) "Новая группа серверов" else "Группа серверов",
            if (standalone) "Проверить изменения" else "Готово",
            cancel = true,
            secure = true,
            fullScreen = true,
            scrollContent = true,
            commit = {
                val title = name.trim()
                if (
                    title.isBlank() ||
                        !isSafeText(title) ||
                        settings.pools.any { it.id != source?.id && it.name.equals(title, true) }
                )
                    throw DisplayIssue("Укажите уникальное название группы серверов.")
                val ids = members.toHashSet()
                val allowed = settings.eligible().filter { it.id in ids }
                if (allowed.isEmpty()) throw DisplayIssue("Отметьте хотя бы один доступный сервер.")
                if (!allowed.supportsExit(pin, country))
                    throw DisplayIssue(
                        if (pin != null) "Верните закреплённый сервер или выберите другой выход."
                        else "Добавьте сервер из выбранной страны или смените выход."
                    )
                val pool = ServerPool(title, members, source?.id ?: newId(), pin, country)
                result = pool
                if (standalone) {
                    val updated =
                        if (source == null) settings.pools + pool
                        else settings.pools.map { if (it.id == pool.id) pool else it }
                    reviewRoutes(settings.copy(pools = updated))
                } else true
            },
        ) {
            Input("Название группы серверов", name, "Например, Европа", limit = 80) { name = it }
            val candidates =
                remember(members) {
                    val ids = members.toHashSet()
                    available.filter { it.id in ids }
                }
            val summary =
                remember(candidates) {
                    candidates
                        .joinToString(limit = 2, truncated = "ещё ${candidates.size - 2}") {
                            if (it.name.length <= 32) it.name
                            else it.name.take(32).dropLastWhile { c -> c.isHighSurrogate() } + "…"
                        }
                        .ifEmpty { "Выбрать подключения" }
                }
            Picker("Серверы · ${candidates.size} из ${available.size}", summary) {
                launch {
                    choosePoolMembers(settings, available, members, pin, country)?.let {
                        members = it
                    }
                }
            }
            if (members.size > candidates.size)
                Caption("Сейчас недоступно · ${members.size - candidates.size}", tone = Amber)
            val choice = pin?.let { "server/$it" } ?: country?.let { "country/$it" } ?: "auto"
            val target =
                when {
                    !candidates.supportsExit(pin, country) -> "Нужно выбрать заново"
                    pin != null -> "Закрепить · " + candidates.first { it.id == pin }.name
                    country != null -> "Только " + (countryName(country) ?: country)
                    else -> "Автовыбор"
                }
            Picker("Выбор выхода", target, enabled = candidates.isNotEmpty()) {
                launch {
                    val choices =
                        listOf("auto" to "Автовыбор") +
                            candidates.mapNotNull { it.country }.distinct().map { code ->
                                "country/$code" to ("Только " + (countryName(code) ?: code))
                            } +
                            candidates.map {
                                "server/" + it.id to "Закрепить · " + settings.display(it)
                            }
                    sheets.choose("Выбор выхода", choices, choice)?.let { value ->
                        if (value == choice) return@let
                        pin = value.takeIf { it.startsWith("server/") }?.substringAfter('/')
                        country = value.takeIf { it.startsWith("country/") }?.substringAfter('/')
                    }
                }
            }
            when {
                !candidates.supportsExit(pin, country) ->
                    Notice(
                        "Закреплённый сервер или страна недоступны. Выберите другой выход или верните сервер в группу.",
                        Amber,
                    )
                pin != null && country != null ->
                    Caption("Сохраняется ограничение по стране · " + (countryName(country) ?: country))
                pin == null && candidates.isNotEmpty() ->
                    Caption("Клиент выберет доступный сервер с наименьшей задержкой.")
                candidates.isEmpty() && available.isEmpty() ->
                    Caption("Добавьте сервер в «Подключениях» или обновите подписку.")
            }
            if (
                candidates.any {
                    it.server.isProxy &&
                        (pin == null || it.id == pin) &&
                        (country == null || it.country == country)
                }
            )
                Notice("Выбранные прокси могут расходовать платный пакет.", Amber)
            if (shared.isNotEmpty())
                Notice("Изменения затронут маршруты «" + shared.joinToString("», «") { it.name } + "».", Amber)
            else if (standalone) {
                Caption("Группу можно назначить в редакторе маршрута.")
                if (source != null)
                    Action("Удалить группу", tone = Rose, flat = true) {
                        launch {
                            if (
                                sheets.confirm(
                                    "Удалить «${source.name}»?",
                                    "Все подключения останутся в списке.",
                                    "Удалить группу",
                                )
                            ) {
                                save(settings.copy(pools = settings.pools - source), deferred = true)
                                sheets.dismiss()
                            }
                        }
                    }
            }
        }
    return result.takeIf { accepted }
}

/** Создать новую группу либо открыть выбранную строку списка маршрутов. */
internal suspend fun Client.managePool(current: ServerPool? = null) {
    val before = data
    if (current != null && current !in before.pools)
        throw DisplayIssue("Группа изменилась. Откройте её заново.")
    editPool(before, current, standalone = true)
}

/** Показать общие назначения до открытия редактора. */
internal suspend fun Client.pools() {
    sheets.show("Группы серверов", secure = true) {
        Action("Добавить группу серверов", Modifier.fillMaxWidth(), R.drawable.ic_plus, primary = true) {
            launch { managePool() }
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
                    launch { managePool(pool) }
                }
            }
        }
    }
}
