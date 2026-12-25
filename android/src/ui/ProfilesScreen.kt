// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.widget.CheckBox
import android.widget.LinearLayout
import java.text.DateFormat
import java.util.Date

/** Добавить подписку, одиночный профиль или настройки с ПК. */
internal fun Main.addConnection() {
    if (!editable()) return
    secureDialog(
        AlertDialog.Builder(this).setTitle("Добавить подключение").setItems(
            arrayOf("По ссылке подписки", "HTTP или HTTPS вручную", "Перенос по QR с ПК")
        ) { _, option ->
            when (option) {
                0 -> subscription()
                1 -> editProfile(-1)
                else -> scan()
            }
        }
    )
}

/** Ограничить число одновременно созданных строк, сохраняя поиск по всему каталогу. */
private const val PROFILES_PER_PAGE = 25

/** Показать фильтры и обновлять только список, чтобы ввод не терял фокус. */
internal fun Main.renderProfiles(body: LinearLayout) =
    with(body) {
        add(button("＋  Добавить подключение", true) { addConnection() }, top = 14)
        val sources = data.subscriptions.associateBy { it.id }
        showSources(body, sources.values)
        val search = field("Серверы и прокси", "Название, страна", connectionSearch, 128)
        val only =
            add(
                CheckBox(this@renderProfiles).apply {
                    text = "Только избранные"
                    isChecked = onlyFavorites
                    setTextColor(Text)
                },
                top = 7,
            )
        val compare = add(button("Сравнить задержку") { compareConnections() }, top = 4)
        val rows = add(column())

        /** Обновить выдачу и доступность сравнения по одному снимку состояния сеанса. */
        fun refresh() {
            val state = Tunnel.state
            val visible = filtered(sources)
            compare.isEnabled = visible.isNotEmpty() && !state.running
            showProfilePage(rows, visible, sources, state)
        }

        only.setOnCheckedChangeListener { _, checked ->
            onlyFavorites = checked
            connectionPage = 0
            refresh()
        }
        search.watchText {
            connectionSearch = it
            connectionPage = 0
            refresh()
        }
        refreshProfiles = ::refresh
        refresh()
    }

/** Показать состояние подписки без ключей и полного адреса. */
private fun Main.showSources(body: LinearLayout, sources: Collection<SubscriptionRecord>) {
    if (sources.isEmpty()) return
    body.section("Подписки")
    val now = System.currentTimeMillis() / 1000
    for (source in sources) {
        val warning = if (source.expired(now)) "Истёк доступ · " else ""
        val schedule = if (source.auto) "Автообновление включено" else "Автообновление отключено"
        val status = source.result ?: "Нет данных"
        body.item(source.name, "$warning$status\n$schedule") { sourceActions(source) }
    }
}

/** После фильтрации и удаления остаться в пределах существующих страниц. */
private fun Main.showProfilePage(
    rows: LinearLayout,
    visible: List<ConnectionRecord>,
    sources: Map<String, SubscriptionRecord>,
    state: Status,
) {
    rows.removeAllViews()
    if (visible.isEmpty()) {
        connectionPage = 0
        rows.note(
            if (data.connections.isEmpty())
                "Добавьте подписку, ручной прокси или перенесите данные с ПК."
            else "Совпадений нет."
        )
        return
    }

    val lastPage = visible.lastIndex / PROFILES_PER_PAGE
    connectionPage = connectionPage.coerceIn(0, lastPage)
    val start = connectionPage * PROFILES_PER_PAGE
    val end = minOf(start + PROFILES_PER_PAGE, visible.size)
    for (connection in visible.subList(start, end)) showConnection(
        rows,
        connection,
        sources[connection.source],
        state,
    )
    if (lastPage == 0) return

    rows.note("Показано ${start + 1}–$end из ${visible.size}")
    if (connectionPage > 0)
        rows.add(button("Предыдущие") { goToProfilePage(connectionPage - 1) }, top = 8)
    if (connectionPage < lastPage)
        rows.add(button("Следующие") { goToProfilePage(connectionPage + 1) }, top = 8)
}

/** Обновить страницу, сохранив текущие поиск и фильтр избранного. */
private fun Main.goToProfilePage(index: Int) {
    connectionPage = index
    navigate(PROFILES_PAGE)
}

/** Отличить истечение доступа, остановку по лимиту, отсутствие измерений и сетевой отказ. */
private fun Main.showConnection(
    rows: LinearLayout,
    connection: ConnectionRecord,
    source: SubscriptionRecord?,
    state: Status,
) {
    val current = connection.id == data.activeId
    val title =
        (if (current) "✓  " else "") + (if (connection.favorite) "★  " else "") + connection.name
    val country = connection.country?.let { Status(countryCode = it).countryWithFlag }
    val measurement =
        if (state.running) state.checks[connection.id] else connectionChecks[connection.id]
    val status =
        when {
            connection.id in state.capped -> "Остановлено по лимиту"
            source?.expired(System.currentTimeMillis() / 1000) == true -> "Истёк доступ"
            measurement == null -> "Не проверено"
            !measurement.available -> measurement.failure ?: "Нет ответа"
            else -> "${measurement.milliseconds} мс"
        }
    val details =
        listOfNotNull(
            source?.name ?: "Свой профиль",
            country,
            connection.server.description,
            status,
        )
    rows.item(title, details.joinToString(" · "), current) {
        connectionActions(connection, measurement)
    }
}

/** Найти серверы выбранных поставщиков и отсортировать измеренные результаты. */
private fun Main.filtered(
    sources: Map<String, SubscriptionRecord> = data.subscriptions.associateBy { it.id }
): List<ConnectionRecord> {
    val query = connectionSearch.trim()
    return data.connections
        .filter { connection ->
            (!onlyFavorites || connection.favorite) &&
                (query.isBlank() ||
                    listOfNotNull(
                            connection.name,
                            connection.country,
                            connection.country?.let { Status(countryCode = it).country },
                            sources[connection.source]?.name,
                        )
                        .any { it.contains(query, true) })
        }
        .sortedWith(
            compareByDescending<ConnectionRecord> { it.favorite }
                .thenBy { it.source.orEmpty() }
                .thenBy {
                    connectionChecks[it.id]?.takeIf { reading -> reading.available }?.milliseconds
                        ?: Int.MAX_VALUE
                }
        )
}

/** Открыть сведения о подписке без вывода личного адреса. */
private fun Main.sourceActions(source: SubscriptionRecord) {
    val commands = mutableListOf("Сведения и настройки" to { subscription(source) })
    if (source.url != null) {
        commands += "Обновить список" to { if (editable()) checkSubscription(source) }
        commands +=
            (if (source.auto) "Отключить автообновление" else "Включить автообновление") to
                {
                    if (editable())
                        save(
                            data.copy(
                                subscriptions =
                                    data.subscriptions.map {
                                        if (it.id == source.id) it.copy(auto = !it.auto) else it
                                    }
                            )
                        )
                    Unit
                }
    }
    commands += "Удалить подписку" to { if (editable()) removeSource(source) }
    menu(source.name, commands)
}

/** Выбрать режим, проверить выход, изменить избранное или удалить профиль. */
private fun Main.connectionActions(connection: ConnectionRecord, reading: ExitReading?) {
    val source = data.subscriptions.find { it.id == connection.source }
    val items = mutableListOf<Pair<String, () -> Unit>>()
    if (source?.expired(System.currentTimeMillis() / 1000) != true) {
        items +=
            "Выбрать для активных правил" to { if (editable()) chooseProfile(connection, false) }
        items += "Одно подключение" to { if (editable()) chooseProfile(connection, true) }
        items += "Проверить выход" to { if (editable()) compareConnections(connection) }
    }
    items +=
        (if (connection.favorite) "Убрать из избранного" else "В избранное") to
            {
                if (editable())
                    save(
                        data.copy(
                            connections =
                                data.connections.map {
                                    if (it.id == connection.id) it.copy(favorite = !it.favorite)
                                    else it
                                }
                        )
                    )
                Unit
            }
    if (connection.manual) {
        items += "Изменить" to { editProfile(data.manual.indexOfFirst { it.id == connection.id }) }
        items += "Удалить" to { if (editable()) removeProfile(connection) }
    } else if (source != null) items += "Подписка «${source.name}»" to { sourceActions(source) }
    val title =
        if (reading == null) connection.name
        else
            connection.name +
                "\n" +
                (reading.ip ?: "Нет данных") +
                " · " +
                DateFormat.getDateTimeInstance().format(Date(reading.time * 1000))
    menu(title, items)
}

/** Подтвердить изменение режима без удаления групп и без запуска VPN. */
private fun Main.chooseProfile(connection: ConnectionRecord, single: Boolean) {
    val message =
        if (single)
            "Останутся безусловные прямые исключения. Все группы сохранятся. Вернуться к ним можно через выбор для активных правил."
        else
            "Выбранный сервер будет использоваться в назначениях «Активный профиль». Остальные назначения сохранятся."
    val impacted =
        data.allGroups.filter {
            !it.alwaysDirect && (single || it.target == "active" || data.single)
        }
    if (impacted.any { it.target == "active" && it.backup == connection.id } && !single) {
        say("В одной из групп этот профиль уже выбран резервным. Сначала измените резерв.")
        return
    }
    val affected =
        if (impacted.isEmpty()) "" else "\nЗатронуты · " + impacted.joinToString { it.name }
    val cost =
        if (connection.server.isProxy && impacted.isNotEmpty())
            "\nВозможен расход платного пакета прокси."
        else ""
    val resume = !single && data.allGroups.any { it.target == "active" && it.paused }
    val impact = if (resume) " Приостановленные назначения активного профиля возобновятся." else ""
    confirm("Выбрать «${connection.name}»?", message + impact + affected + cost, "Выбрать") {
        /** Снять приостановку только у явно возобновляемых назначений активного профиля. */
        fun apply(group: RouteGroup) =
            if (resume && group.target == "active") group.copy(paused = false) else group
        if (
            save(
                data.copy(
                    activeId = connection.id,
                    single = single,
                    groups = data.groups.map(::apply),
                    rest = apply(data.rest),
                )
            )
        )
            navigate(HOME_PAGE)
    }
}

/** Показать зависимые группы и все доступные варианты замены. */
private fun Main.removeProfile(connection: ConnectionRecord) {
    val affected = data.affected(setOf(connection.id))
    val choices =
        data.connections.filter {
            it.id != connection.id &&
                data.subscriptions
                    .find { subscription -> subscription.id == it.source }
                    ?.expired(System.currentTimeMillis() / 1000) != true
        }
    val note =
        if (affected.isEmpty()) "Связанных групп нет."
        else "Затронуты группы «" + affected.joinToString("», «") + "»."
    /** Удалить подключение с выбранной заменой после подтверждения. */
    fun remove(replacement: ConnectionRecord?) {
        val action =
            if (replacement == null) "Затронутые маршруты остановятся."
            else "Замена на «${replacement.name}» может изменить расход и видимый IP."
        confirm("Удалить «${connection.name}»?", note + "\n" + action, "Удалить") {
            try {
                save(data.removeConnection(connection.id, replacement?.id))
            } catch (error: DisplayIssue) {
                say(error.message.orEmpty())
            }
        }
    }
    if (affected.isEmpty() || choices.isEmpty()) remove(null)
    else
        menu(
            note,
            listOf("Приостановить маршруты" to { remove(null) }) +
                choices.map { next ->
                    ("Заменить на " +
                        next.name +
                        " · " +
                        (data.subscriptions.find { it.id == next.source }?.name
                            ?: "Свой профиль")) to { remove(next) }
                },
        )
}

/** Проверить видимые серверы по очереди через настоящий транспорт без создания VPN. */
private fun Main.compareConnections(only: ConnectionRecord? = null, confirmed: Boolean = false) {
    val blocked = Vault.traffic(this).closed(data)
    val checks =
        (only?.let { listOf(it) } ?: filtered()).filter { connection ->
            connection.id !in blocked &&
                data.subscriptions
                    .find { it.id == connection.source }
                    ?.expired(System.currentTimeMillis() / 1000) != true
        }
    if (checks.isEmpty()) {
        say("Нет доступных серверов. Проверьте лимиты и срок действия.")
        return
    }
    if (!confirmed && checks.any { it.server.scheme == "http" }) {
        confirm(
            "Проверка HTTP",
            "Данные входа HTTP передаются до прокси без шифрования.",
            "Проверить",
        ) {
            compareConnections(only, true)
        }
        return
    }
    val dialog =
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle("Проверка выходов")
                .setMessage("Начинаем проверку…")
                .setNegativeButton("Остановить", null)
        )
    /** Проверить следующий узел, пока открыт диалог и не начат сеанс VPN. */
    fun next(index: Int) {
        if (!dialog.isShowing || isDestroyed) return
        if (index == checks.size || Tunnel.state.running) {
            dialog.dismiss()
            return
        }
        val connection = checks[index]
        dialog.setMessage("Сервер ${index+1} из ${checks.size} · ${connection.name}")
        Tunnel.test(applicationContext, connection.server) { reading ->
            runOnUiThread {
                if (dialog.isShowing && !isDestroyed) {
                    connectionChecks[connection.id] = reading
                    next(index + 1)
                }
            }
        }
    }
    dialog.setOnDismissListener { if (!isDestroyed) navigate(PROFILES_PAGE) }
    next(0)
}
