// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.widget.CheckBox
import android.widget.LinearLayout

/** Открыть полученный набор без изменения хранилища и активного сеанса. */
internal fun Main.reviewTransfer(incoming: TransferBundle) {
    if (!editable()) return
    val draft = TransferDraft(data, incoming, installed.keys)
    val body = column()
    val settings = incoming.data
    showTransferProfiles(body, settings)
    chooseLinks(body, draft)
    if (settings.limits.isNotEmpty()) chooseLimits(body, draft)
    if (incoming.rules) chooseTransferRules(body, draft)
    form(if (incoming.legacy) "Импорт с ПК · RP1" else "Импорт с ПК · RP2", body, "Проверить") {
        if (settings.connections.isEmpty() && !draft.replaceRules)
            throw DisplayIssue(
                "Для переноса только правил подтвердите замену или нажмите «Отмена»."
            )
        val next =
            try {
                draft.preview()
            } catch (conflict: RuleConflict) {
                throw DisplayIssue(
                    "Противоречие при сопоставлении. " +
                        conflict.message +
                        " Выберите другое приложение."
                )
            }
        finishTransfer(draft, next)
    }
}

/** Показать безопасное описание входящих профилей до выдачи разрешений на перенос. */
private fun Main.showTransferProfiles(body: LinearLayout, settings: ClientSettings) {
    body.notice(
        "Профилей с данными входа · " +
            settings.connections.size +
            ". Отмена оставит настройки телефона без изменений."
    )
    if (settings.connections.isNotEmpty()) {
        val list = body.card()
        for (server in settings.connections.take(6)) {
            val item = list.listRow()
            val proxy = server.server.isProxy
            item.tile(
                if (proxy) R.drawable.ic_brief else R.drawable.ic_shield,
                if (proxy) Amber else Sky,
            )
            val labels = item.add(column(), 0, left = 9, weight = 1f)
            labels.add(label(server.name, 14, Text, true))
            val country = Status(countryCode = server.country).country
            val source =
                settings.subscriptions.find { it.id == server.source }?.name ?: "Свой профиль"
            labels.add(
                label(
                    listOfNotNull(country, server.server.description, source).joinToString(" · "),
                    12,
                ),
                top = 2,
            )
        }
        if (settings.connections.size > 6)
            body.add(
                link("Все подключения") {
                    info(
                        "Состав переноса",
                        settings.connections.joinToString("\n") { settings.display(it) },
                    )
                },
                Auto,
            )
    }
}

/** Сохранить лимиты и историю телефона, предложить добавление отсутствующих ограничений. */
private fun Main.chooseLimits(body: LinearLayout, draft: TransferDraft) {
    val settings = draft.incoming.data
    body.add(
        transferCheck("Добавить новые лимиты · " + settings.limits.size) { draft.useLimits = it },
        top = 10,
    )
    body.note(
        "Существующие ограничения и история телефона сохраняются. Расход компьютера не переносится."
    )
}

/** Запросить согласие на замену правил и предложить сопоставление недостающих назначений. */
private fun Main.chooseTransferRules(body: LinearLayout, draft: TransferDraft) {
    val settings = draft.incoming.data
    body.section("Маршруты")
    body.add(
        transferCheck("Заменить правила телефона правилами компьютера") { draft.replaceRules = it },
        top = 8,
    )
    body.note(settings.allGroups.joinToString("\n") { it.name + " → " + settings.target(it) })
    if (settings.single)
        body.note("На компьютере выбран режим одного подключения. Группы сохранятся.")
    if (settings.catalog != null && settings.catalog != data.catalog)
        body.note(
            "Закреплённые адреса компьютера сохранятся независимо от версии V2Fly на телефоне."
        )
    chooseMissing(body, draft)
    chooseApplications(body, draft)
}

/** Создать отдельное явное согласие, изначально выключенное. */
private fun Main.transferCheck(title: String, changed: (Boolean) -> Unit) =
    CheckBox(this).apply {
        text = title
        setTextColor(Text)
        textSize = 15f
        isSaveEnabled = false
        setOnCheckedChangeListener { _, checked -> changed(checked) }
    }

/** Предлагать доступ к источнику только при наличии ссылки в полученном наборе. */
private fun Main.chooseLinks(body: LinearLayout, draft: TransferDraft) {
    val sources = draft.incoming.data.subscriptions
    if (sources.isEmpty()) return
    body.section("Доступ к подпискам")
    val links = sources.filter { it.url != null }
    body.note(
        "Без доступа к обновлению останутся только полученные серверы. Автообновление новых подписок выключено."
    )
    if (links.isEmpty()) {
        body.note("Компьютер не передал ссылки обновления.")
        return
    }
    val summary = body.note("Ссылки не выбраны")
    body.add(
        button("Выбрать ссылки обновления") {
            pick("Сохранить доступ", links.map { it.id to it.name }, draft.access) { ids ->
                draft.access.clear()
                draft.access.addAll(ids)
                summary.text =
                    if (ids.isEmpty()) "Ссылки не выбраны"
                    else
                        "Будут сохранены ссылки · " +
                            links.filter { it.id in ids }.joinToString { it.name }
            }
        },
        top = 8,
    )
}

/** Выбрать локальный выход или явно оставить зависимые группы остановленными. */
private fun Main.chooseMissing(body: LinearLayout, draft: TransferDraft) {
    if (draft.missing.isEmpty()) return
    body.section("Не переданы подключения")
    body.note(
        "Без замены зависимые группы будут приостановлены. Замена на прокси может расходовать платный пакет."
    )
    val options =
        listOf("" to "Приостановить зависимые группы") +
            draft.local.connections.map { it.id to draft.local.display(it) }
    chooseMapping(body, "Сопоставить подключение", draft.missing, options, draft.replacements)
}

/** Показать несовместимые записи и известные соответствия до применения правил. */
private fun Main.chooseApplications(body: LinearLayout, draft: TransferDraft) {
    if (draft.applications.isEmpty()) return
    body.section("Приложения")
    body.note(
        "Программы Windows без замены останутся неактивными. " +
            "Отсутствующий пакет Android сможет совпасть только после установки. Проверьте исключения банка."
    )
    val options =
        listOf("" to "Оставить исходную запись") +
            installed.entries.sortedBy { it.value }.map { it.key to (it.value + " · " + it.key) }
    chooseMapping(
        body,
        "Сопоставить приложение",
        draft.applications.associate { it.key to it.name },
        options,
        draft.mapped,
    )
}

/** Использовать списки с поиском, не создавая отдельных кнопок для тысяч правил. */
internal fun Main.chooseMapping(
    body: LinearLayout,
    title: String,
    entries: Map<String, String>,
    choices: List<Pair<String, String>>,
    mapping: MutableMap<String, String>,
) {
    val names = choices.toMap()
    /** Связать прежнюю запись с выбранным назначением на телефоне. */
    fun label(key: String) = entries.getValue(key) + " → " + names[mapping[key].orEmpty()]
    val overview = body.note(entries.keys.joinToString("\n", transform = ::label))
    /** Предложить доступные назначения для конкретной записи. */
    fun choose(key: String) {
        pick(entries.getValue(key), choices, listOf(mapping[key].orEmpty()), single = true) { ids ->
            val selected = ids.single()
            if (selected.isEmpty()) mapping.remove(key) else mapping[key] = selected
            overview.text = entries.keys.joinToString("\n", transform = ::label)
        }
    }
    body.add(
        button(title, color = Mint) {
            if (entries.size == 1) choose(entries.keys.first())
            else
                pick(title, entries.keys.map { it to label(it) }, emptyList(), single = true) {
                    choose(it.single())
                }
        },
        top = 8,
    )
}

/** Показать изменения после сопоставления, проверить ядро и сохранить ровно одну ревизию. */
private fun Main.finishTransfer(draft: TransferDraft, next: ClientSettings) {
    val plan = SessionPlan(next)
    val summary = buildString {
        append("Новых подключений · " + (next.connections.size - draft.local.connections.size))
        append("\nНовых лимитов · " + (next.limits.size - draft.local.limits.size))
        append("\nСсылок для обновления выбрано · " + draft.access.size)
        append("\nАктивный профиль · " + (next.current?.name ?: "не выбран"))
        if (draft.replaceRules) {
            append(
                "\n\nТекущие группы и общий маршрут будут заменены. Системные исключения телефона сохранятся."
            )
            val catalog = ServiceCatalog.read(next.catalog)
            val versions = catalog.services.mapNotNull { it.release }.distinct()
            if (versions.isNotEmpty())
                append("\nВыпуски выбранных наборов · " + versions.joinToString())
            for (group in next.allGroups) {
                append("\n\n" + group.name + " → " + next.target(group))
                if (group.items.isNotEmpty()) append("\n" + members(group, catalog))
                append("\n" + next.failure(group))
                val route = plan.routes.find { it.id == group.id }
                if (route != null && route.servers.any { plan.servers.getValue(it).isProxy })
                    append("\nВозможен расход платного прокси.")
            }
        } else append("\nПравила телефона сохранятся.")
        append("\n\nПосле переноса устройства работают независимо.")
    }
    confirm("Сохранить импорт?", summary, "Сохранить") {
        Tunnel.validatePlan(applicationContext, plan) { success ->
            runOnUiThread {
                if (isDestroyed || isFinishing) return@runOnUiThread
                if (!success || data.revision != draft.local.revision) {
                    journal.warning("ImportRejected")
                    say("Не удалось применить импорт. Проверьте настройки и повторите перенос.")
                } else if (save(next)) {
                    connectionChecks.clear()
                    undoRoutes = null
                    navigate(HOME_PAGE)
                    journal.info("ImportComplete")
                    say("Импорт завершён.")
                }
            }
        }
    }
}
