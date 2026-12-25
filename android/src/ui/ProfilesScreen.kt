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

/** Показать серверы, явно раскрывая источник и отличая пропущенное измерение от ошибки. */
internal fun Main.renderProfiles(body: LinearLayout) =
    with(body) {
        add(button("＋  Добавить подключение", true) { addConnection() }, top = 14)
        val sources = data.subscriptions.associateBy { it.id }
        if (sources.isNotEmpty()) {
            section("Подписки")
            sources.values.forEach { source ->
                val warning = source.expired(System.currentTimeMillis() / 1000)
                item(
                    source.name,
                    (if (warning) "Истёк доступ · " else "") +
                        (source.result ?: "Нет данных") +
                        "\n" +
                        if (source.auto) "Автообновление включено" else "Автообновление отключено",
                ) {
                    sourceActions(source)
                }
            }
        }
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
        /** Обновить видимые результаты поиска без замены поля ввода. */
        fun refresh() {
            rows.removeAllViews()
            val visible = filtered()
            compare.isEnabled = visible.isNotEmpty() && !Tunnel.state.running
            if (visible.isEmpty())
                rows.note(
                    if (data.connections.isEmpty())
                        "Добавьте подписку, ручной прокси или перенесите данные с ПК."
                    else "Совпадений нет."
                )
            val start =
                (connectionPage * 25).coerceAtMost(((visible.size - 1) / 25).coerceAtLeast(0) * 25)
            for (connection in visible.drop(start).take(25)) {
                val current = connection.id == data.activeId
                val title =
                    (if (current) "✓  " else "") +
                        (if (connection.favorite) "★  " else "") +
                        connection.name
                val country = connection.country?.let { Status(countryCode = it).countryWithFlag }
                val measurement =
                    if (Tunnel.state.running) Tunnel.state.checks[connection.id]
                    else connectionChecks[connection.id]
                val status =
                    when {
                        connection.id in Tunnel.state.capped -> "Остановлено по лимиту"
                        sources[connection.source]?.expired(System.currentTimeMillis() / 1000) ==
                            true -> "Истёк доступ"
                        measurement == null -> "Не проверено"
                        !measurement.available -> measurement.failure ?: "Нет ответа"
                        else -> "${measurement.milliseconds} мс"
                    }
                rows.item(
                    title,
                    listOfNotNull(
                            sources[connection.source]?.name ?: "Свой профиль",
                            country,
                            connection.server.description,
                            status,
                        )
                        .joinToString(" · "),
                    current,
                ) {
                    connectionActions(connection, measurement)
                }
            }
            if (visible.size > 25) {
                rows.note("Показано ${start+1}–${minOf(start+25,visible.size)} из ${visible.size}")
                if (start > 0)
                    rows.add(
                        button("Предыдущие") {
                            connectionPage = start / 25 - 1
                            navigate(PROFILES_PAGE)
                        },
                        top = 8,
                    )
                if (start + 25 < visible.size)
                    rows.add(
                        button("Следующие") {
                            connectionPage = start / 25 + 1
                            navigate(PROFILES_PAGE)
                        },
                        top = 8,
                    )
            }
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

/** Найти серверы выбранных поставщиков и отсортировать измеренные результаты. */
private fun Main.filtered(): List<ConnectionRecord> {
    val query = connectionSearch.trim()
    val sources = data.subscriptions.associateBy { it.id }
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
