// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.RadioButton
import androidx.compose.material3.RadioButtonDefaults
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp

/**
 * Выбор сервера внутри подключения. Пустой ключ объединяет записи, добавленные вручную.
 *
 * @param initial Ранее выбранный сервер или отсутствие доступного назначения.
 */
internal class ServerChoice(initial: ConnectionRecord?) {
    var source by mutableStateOf(initial?.let { it.source.orEmpty() })
    var id by mutableStateOf(initial?.id)

    /** При смене подключения выбор сервера нужно подтвердить заново. */
    fun selectSource(key: String) {
        if (source != key) {
            source = key
            id = null
        }
    }
}

/**
 * Черновик назначения переживает вложенные панели и не меняет работающий сеанс.
 *
 * @property before Настройки, на которых открыт редактор.
 * @param original Исходная группа, отсутствует при создании.
 * @param suggestion Сервер из карточки подключения.
 */
internal class RouteDestination(
    val before: ClientSettings,
    original: RouteGroup?,
    suggestion: String?,
) {
    val eligible = before.eligible()
    var mode by mutableStateOf(if (suggestion != null) "profile" else original?.target.orEmpty())
    val primary =
        ServerChoice(
            eligible.find { it.id == (suggestion ?: original?.takeIf { rule -> rule.target == "profile" }?.ref) }
        )
    val reserve = ServerChoice(eligible.find { it.id == original?.backup })
    var failure by mutableStateOf(original?.failure ?: "stop")
    var pools by mutableStateOf(before.pools)
    var pool by mutableStateOf(before.pools.find { original?.target == "pool" && it.id == original.ref })

    /** Сохранить правку набора в памяти до подтверждения родительской группы. */
    fun selectPool(value: ServerPool) {
        pools = pools.filterNot { it.id == value.id } + value
        pool = value
    }

    /** Не предлагать как резерв ни основной сервер, ни другие узлы выбранного набора. */
    fun reserveOptions(): List<ConnectionRecord> {
        val selectedPool = pool.takeIf { mode == "pool" }
        val excluded = selectedPool?.members?.toSet() ?: setOfNotNull(primary.id)
        val country = selectedPool?.country
        return eligible.filter { it.id !in excluded && (country == null || it.country == country) }
    }

    /** Проверить назначение и не подменять отсутствующие серверы выходом напрямую. */
    fun reference(): String? =
        when (mode) {
            "direct" -> null
            "profile" ->
                primary.id?.takeIf { id -> eligible.any { it.id == id } }
                    ?: throw DisplayIssue("Выберите подключение и сервер.")
            "pool" -> pool?.id ?: throw DisplayIssue("Выберите или создайте группу серверов.")
            else -> throw DisplayIssue("Выберите, через что подключаться.")
        }

    /** Вернуть только явно выбранный допустимый резерв. */
    fun backup(): String? {
        if (mode == "direct" || failure != "backup") return null
        return reserveOptions().find { it.id == reserve.id }?.id
            ?: throw DisplayIssue("Выберите отдельный резервный сервер.")
    }
}

/** Совместить выбор подключения с поиском по серверам только этого источника. */
@Composable
private fun Client.ServerFields(
    settings: ClientSettings,
    available: List<ConnectionRecord>,
    choice: ServerChoice,
    backup: Boolean,
) {
    if (available.isEmpty()) {
        Notice(
            if (backup) "Для резерва нужен сервер вне основного назначения."
            else "Добавьте сервер в «Подключениях».",
            Amber,
        )
        return
    }
    val sources =
        remember(available, settings) {
            val names = settings.subscriptions.associate { it.id to it.name }
            available.map { it.source.orEmpty() }.distinct().sortedBy { it.isNotEmpty() }.map {
                it to (names[it] ?: "Свои подключения")
            }
        }
    val source = sources.find { it.first == choice.source } ?: sources.singleOrNull()
    val connectionLabel = if (backup) "Подключение для резерва" else "Подключение"
    val serverLabel = if (backup) "Резервный сервер" else "Сервер"
    Picker(connectionLabel, source?.second ?: "Выбрать подключение", enabled = sources.size > 1) {
        launch {
            sheets.choose(connectionLabel, sources, source?.first)?.let { choice.selectSource(it) }
        }
    }
    val servers =
        remember(available, source) { available.filter { it.source.orEmpty() == source?.first } }
    val selected = remember(servers, choice.id) { servers.find { it.id == choice.id } }
    Picker(serverLabel, selected?.shortName() ?: "Выбрать сервер", enabled = servers.isNotEmpty()) {
        launch {
            val options = servers.map { it.id to it.shortName() }
            sheets.choose(serverLabel, options, selected?.id)?.let { key ->
                choice.source = source?.first
                choice.id = key
            }
        }
    }
    if (selected?.server?.isProxy == true)
        Caption(
            if (backup) "При переходе на резерв будет расходоваться пакет прокси."
            else "Основной сервер расходует пакет прокси.",
            tone = Amber,
        )
}

/** Переключатель назначения поддерживает клавиатуру и экранное чтение. */
@Composable
private fun ModeOption(
    title: String,
    detail: String,
    icon: Int,
    selected: Boolean,
    select: () -> Unit,
) {
    val shape = RoundedCornerShape(12.dp)
    Row(
        Modifier.fillMaxWidth()
            .clip(shape)
            .background(if (selected) Selected else Field)
            .border(1.dp, if (selected) Mint else Outline, shape)
            .selectable(selected, role = Role.RadioButton, onClick = select)
            .padding(horizontal = 13.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Symbol(icon, if (selected) Mint else Soft, 21)
        Column(Modifier.weight(1f)) {
            Title(title, size = 14, color = if (selected) Mint else Fore)
            Caption(detail, size = 12)
        }
        RadioButton(
            selected,
            onClick = null,
            colors = RadioButtonDefaults.colors(selectedColor = Mint, unselectedColor = Soft),
        )
    }
}

/** Выбрать общий набор или создать его, не закрывая редактор маршрута. */
@Composable
private fun Client.PoolFields(fields: RouteDestination, suggestion: String) {
    val selected = fields.pool
    if (fields.pools.isEmpty())
        Caption("Групп серверов пока нет. Можно объединить серверы разных подключений.")
    else
        Picker("Выбор группы", selected?.name ?: "Выбрать группу серверов") {
            launch {
                val options = fields.pools.map { it.id to it.name }
                sheets.choose("Группы серверов", options, selected?.id)?.let { id ->
                    fields.pool = fields.pools.find { it.id == id }
                }
            }
        }
    if (selected != null)
        CardGroup(background = Field) {
            Entry(
                "Изменить группу серверов",
                "Серверов · " + selected.members.size,
                R.drawable.ic_layers,
                Sky,
            ) {
                launch {
                    editPool(fields.before.copy(pools = fields.pools), selected)?.let(fields::selectPool)
                }
            }
        }
    Action(
        "Добавить группу серверов",
        icon = R.drawable.ic_plus,
        primary = fields.pools.isEmpty(),
        flat = fields.pools.isNotEmpty(),
    ) {
        launch {
            editPool(fields.before.copy(pools = fields.pools), null, suggestion)?.let(fields::selectPool)
        }
    }
}

/** Отделить выбор выхода от действия при отказе. Прямой выход не требует резерва. */
@Composable
internal fun Client.DestinationFields(fields: RouteDestination, suggestion: String) {
    Heading("Куда направлять трафик")
    Column(Modifier.selectableGroup(), verticalArrangement = Arrangement.spacedBy(7.dp)) {
        ModeOption("Напрямую", "Обычная сеть", R.drawable.ic_globe, fields.mode == "direct") {
            fields.mode = "direct"
        }
        ModeOption("Один сервер", "Прокси или VPN", R.drawable.ic_router, fields.mode == "profile") {
            fields.mode = "profile"
        }
        ModeOption("Группа серверов", "Автовыбор или закрепление", R.drawable.ic_layers, fields.mode == "pool") {
            fields.mode = "pool"
        }
    }
    when (fields.mode) {
        "profile" -> {
            ServerFields(fields.before, fields.eligible, fields.primary, false)
            if (fields.eligible.isEmpty()) return
        }
        "pool" -> {
            PoolFields(fields, suggestion)
            if (fields.pool == null) return
        }
        else -> return
    }
    val policies =
        buildList {
            if (fields.mode == "pool") {
                add("stop" to "Остановить, если все серверы недоступны")
                add("immediate" to "Остановить сразу при обрыве")
            } else {
                val stop = if (fields.failure == "immediate") "immediate" else "stop"
                add(stop to "Остановить передачу")
            }
            add("backup" to "Перейти на резервный сервер")
            add("direct" to "Перейти напрямую")
        }
    Picker("Если сервер недоступен", policies.first { it.first == fields.failure }.second) {
        launch {
            sheets.choose("При обрыве", policies, fields.failure)?.let { fields.failure = it }
        }
    }
    if (fields.mode == "pool" && fields.failure in listOf("backup", "direct"))
        Caption("Сначала проверяются остальные разрешённые серверы группы.")
    when (fields.failure) {
        "backup" -> {
            val options =
                remember(fields, fields.mode, fields.pool, fields.primary.id) { fields.reserveOptions() }
            if (fields.mode == "pool" && fields.pool?.country != null && options.isEmpty())
                Notice("Нужен отдельный резервный сервер в закреплённой стране.", Amber)
            else ServerFields(fields.before, options, fields.reserve, true)
        }
        "direct" -> Notice("При отказе сайты увидят IP обычной сети.", Amber)
    }
}
