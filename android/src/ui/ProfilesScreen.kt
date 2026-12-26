// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.view.Gravity
import android.widget.LinearLayout
import java.text.DateFormat
import java.util.Date

/** Добавить подписку, одиночный профиль или настройки с ПК. */
internal fun Main.addConnection() {
    if (!editable()) return
    menu(
        "Добавить подключение",
        listOf(
            "По ссылке подписки" to { subscription() },
            "Прокси вручную · HTTP или HTTPS" to { editProfile(-1) },
            "Сканировать QR с ПК" to { scan() },
        ),
        icons = listOf(R.drawable.ic_link, R.drawable.ic_box, R.drawable.ic_qr),
    )
}

/** Ограничить число одновременно созданных строк, сохраняя поиск по всему каталогу. */
private const val PROFILES_PER_PAGE = 25

/** Оставить фильтры на месте при вводе запроса и обновлении замеров. */
internal fun Main.renderProfiles(body: LinearLayout) {
    val sources = data.subscriptions.associateBy { it.id }
    val controls = body.add(row(), top = 7)
    val search = profileSearch(controls)
    val star =
        controls.add(iconAction(R.drawable.ic_star, "Только избранные") {}, dp(48), dp(48), top = 4)
    val rows = body.add(column())
    val compare =
        body.add(
            link("Сравнить задержку", R.drawable.ic_signal) { compareConnections() },
            Auto,
            top = 7,
        )

    /** Показать одну страницу и различить состояние фильтра значком и подписью. */
    fun refresh() {
        val state = Tunnel.state
        val visible = filtered(sources)
        star.isSelected = onlyFavorites
        star.contentDescription =
            if (onlyFavorites) "Показать все подключения" else "Только избранные"
        star.setColorFilter(if (onlyFavorites) Amber else Soft)
        compare.isEnabled = visible.isNotEmpty() && !state.running
        compare.visibility =
            if (compare.isEnabled) android.view.View.VISIBLE else android.view.View.GONE
        showProfilePage(rows, visible, sources, state)
    }

    star.setOnClickListener {
        onlyFavorites = !onlyFavorites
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

/** Сохранить строку поиска при переключении фильтров и обновлении замеров. */
private fun Main.profileSearch(controls: LinearLayout): android.widget.EditText {
    val fieldArea = controls.add(column(), 0, weight = 1f)
    val search =
        fieldArea.field(
            "",
            if (largeText) "Поиск" else "Название, страна или источник",
            connectionSearch,
            128,
        )
    search.contentDescription = "Поиск подключений"
    search.textSize = 14f
    search.icon(R.drawable.ic_search, Hint)
    return search
}

/** Объединить серверы по источникам, оставляя настройки доступными даже для пустой подписки. */
private fun Main.showProfilePage(
    rows: LinearLayout,
    visible: List<ConnectionRecord>,
    sources: Map<String, SubscriptionRecord>,
    state: Status,
) {
    rows.removeAllViews()
    val lastPage = maxOf(0, visible.lastIndex / PROFILES_PER_PAGE)
    connectionPage = connectionPage.coerceIn(0, lastPage)
    val start = connectionPage * PROFILES_PER_PAGE
    val end = minOf(start + PROFILES_PER_PAGE, visible.size)
    val grouped = visible.subList(start, end).groupBy { it.source }
    val direct = grouped[null].orEmpty()
    rows.heading(
        "Свои подключения",
        link(if (largeText) "QR" else "Сканировать QR", R.drawable.ic_qr) { scan() }
            .apply { contentDescription = "Сканировать QR" },
    )
    if (direct.isNotEmpty()) {
        val list = rows.card(0)
        direct.forEach { showConnection(list, it, null, state) }
    } else if (visible.isEmpty()) {
        rows.note(
            if (data.connections.isEmpty())
                "Нажмите «Добавить», чтобы сохранить подписку или свой прокси."
            else "Совпадений нет. Измените запрос или фильтр избранного."
        )
    } else rows.note("Нет личных профилей на этой странице.")

    if (sources.isNotEmpty()) showSubscriptions(rows, grouped, sources, state)
    if (lastPage > 0) profilePager(rows, start, end, visible.size, lastPage)
}

/** Даже при пустом списке серверов подпиской можно управлять через её заголовок. */
private fun Main.showSubscriptions(
    rows: LinearLayout,
    grouped: Map<String?, List<ConnectionRecord>>,
    sources: Map<String, SubscriptionRecord>,
    state: Status,
) {
    val actions = sources.values.map { source -> source.name to { sourceActions(source) } }
    rows.heading(
        "Подписки",
        link(if (largeText) "" else "Управление", R.drawable.ic_settings) {
                menu("Подписки", actions)
            }
            .apply {
                contentDescription = "Управление подписками"
                minWidth = dp(48)
            },
    )
    val used = data.connections.mapNotNull { it.source }.toSet()
    for (source in sources.values) {
        val servers = grouped[source.id].orEmpty()
        if (servers.isEmpty() && (source.id in used || connectionPage > 0)) continue
        val list = rows.card(5)
        sourceHeader(list, source)
        servers.forEach { showConnection(list, it, source, state) }
    }
}

/** Обозначить срок действия и открыть параметры конкретного поставщика. */
private fun Main.sourceHeader(list: LinearLayout, source: SubscriptionRecord) {
    val expired = source.expired(System.currentTimeMillis() / 1000)
    val state = if (expired) "Истёк доступ" else source.result ?: "Нет данных"
    val header = list.listRow(0xff172539.toInt()) { sourceActions(source) }
    header.tile(R.drawable.ic_layers, if (expired) Amber else Sky)
    val labels = header.add(column(), 0, left = 9, weight = 1f)
    labels.add(label(source.name, 14, Text, true).limitLines(2))
    val schedule = if (source.auto) "Автообновление" else "Вручную"
    labels.add(label("$state · $schedule", 12, if (expired) Amber else Soft).limitLines(2), top = 4)
    header.add(symbol(R.drawable.ic_settings, Soft), dp(19), dp(19), left = 8)
}

/** Показать навигацию только для длинной выдачи. */
private fun Main.profilePager(rows: LinearLayout, start: Int, end: Int, total: Int, lastPage: Int) {
    rows.note("Показано ${start+1}–$end из $total")
    val commands = rows.add(row(), top = 7)
    if (connectionPage > 0)
        commands.add(button("Предыдущие") { goToProfilePage(connectionPage - 1) }, 0, weight = 1f)
    if (connectionPage < lastPage)
        commands.add(
            button("Следующие") { goToProfilePage(connectionPage + 1) },
            0,
            left = 5,
            weight = 1f,
        )
}

/** Обновить страницу, сохранив текущие поиск и фильтр избранного. */
private fun Main.goToProfilePage(index: Int) {
    connectionPage = index
    navigate(PROFILES_PAGE)
}

/** Разместить активное имя, протокол, состояние и избранное на двух строках. */
private fun Main.showConnection(
    rows: LinearLayout,
    connection: ConnectionRecord,
    source: SubscriptionRecord?,
    state: Status,
) {
    val current = connection.id == data.activeId
    val reading =
        if (state.running) state.checks[connection.id] else connectionChecks[connection.id]
    val row =
        rows.listRow(if (current) Selected else Panel) { connectionActions(connection, reading) }
    row.setPadding(dp(13), dp(6), dp(2), dp(6))
    row.minimumHeight = dp(65)
    val country = Status(countryCode = connection.country)
    if (country.country != null)
        row.add(label(country.countryWithFlag.substringBefore('\u00a0'), 20), Auto)
    else row.add(symbol(R.drawable.ic_box, Soft), dp(23), dp(23))
    val labels = row.add(column(), 0, left = 9, weight = 1f)
    val title = if (current) "✓  " + connection.name else connection.name
    labels.add(label(title, 14, if (current) Mint else Text, true).limitLines(2))
    val description =
        listOfNotNull(country.country, connection.server.description).joinToString(" · ")
    labels.add(label(description, 12, Soft).limitLines(2), top = 3)
    val meter = connectionMeter(state.restriction(connection.id), source, reading)
    if (largeText) labels.add(meter, Auto, top = 3) else row.add(meter, Auto, left = 5)
    val action = if (connection.favorite) "Убрать из избранного" else "В избранное"
    val star =
        iconAction(
            R.drawable.ic_star,
            "$action · ${connection.name}",
            if (connection.favorite) Amber else Hint,
        ) {
            toggleFavorite(connection)
        }
    star.isSelected = connection.favorite
    row.add(star, dp(48), dp(48))
}

/** Отдать приоритет остановке и сроку действия, даже если предыдущая проба прошла успешно. */
private fun Main.connectionMeter(
    restriction: String?,
    source: SubscriptionRecord?,
    reading: ExitReading?,
): android.widget.TextView {
    val issue =
        when {
            restriction != null -> restriction
            source?.expired(System.currentTimeMillis() / 1000) == true -> "Истёк доступ"
            reading != null && !reading.available -> "Нет ответа"
            else -> null
        }
    val meter =
        when {
            issue != null -> label(issue, 12, Amber)
            reading == null -> label("Нет замера", 12, Soft)
            else ->
                label("${reading.milliseconds} мс", 12, Text).icon(R.drawable.ic_signal, Mint, 15)
        }
    meter.gravity = Gravity.END
    meter.maxWidth = dp(94)
    return meter
}

/** Обновить отметку после проверки доступности редактирования. */
private fun Main.toggleFavorite(connection: ConnectionRecord) {
    if (!editable()) return
    val changed =
        data.connections.map {
            if (it.id == connection.id) it.copy(favorite = !it.favorite) else it
        }
    save(data.copy(connections = changed))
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
            compareBy<ConnectionRecord> { it.source.orEmpty() }
                .thenByDescending { it.favorite }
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
                toggleFavorite(connection)
            }
    if (connection.manual) {
        items += "Изменить" to { editProfile(data.manual.indexOfFirst { it.id == connection.id }) }
        items += "Удалить" to { if (editable()) removeProfile(connection) }
    } else if (source != null) items += "Подписка «${source.name}»" to { sourceActions(source) }
    val details = buildString {
        appendLine(data.display(connection))
        append(connection.server.description)
        if (reading != null) {
            appendLine()
            appendLine(
                if (reading.available)
                    (reading.ip ?: "IP неизвестен") + " · " + reading.milliseconds + " мс"
                else reading.failure ?: "Нет ответа"
            )
            append(DateFormat.getDateTimeInstance().format(Date(reading.time * 1000)))
        }
    }
    menu(connection.name, items, details)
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
    measureConnections(checks)
}

/** Выполнить разрешённые пробы по очереди и остановиться при закрытии окна или запуске VPN. */
private fun Main.measureConnections(checks: List<ConnectionRecord>) {
    val revision = data.revision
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
        if (index == checks.size || Tunnel.state.running || data.revision != revision) {
            dialog.dismiss()
            return
        }
        val connection = checks[index]
        dialog.setMessage("Сервер ${index+1} из ${checks.size} · ${connection.name}")
        Tunnel.test(applicationContext, connection.server) { reading ->
            runOnUiThread {
                if (dialog.isShowing && !isDestroyed) {
                    if (!Tunnel.state.running && data.revision == revision)
                        connectionChecks[connection.id] = reading
                    next(index + 1)
                }
            }
        }
    }
    dialog.setOnDismissListener { if (!isDestroyed) navigate(PROFILES_PAGE) }
    next(0)
}
