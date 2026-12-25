// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.text.InputType
import android.view.View
import android.widget.CheckBox

/**
 * Изменить несколько сервисов, приложений и разрешённых серверов в одном черновике.
 *
 * @param original Редактируемая группа или null при создании.
 */
internal fun Main.editGroup(original: RouteGroup? = null) {
    val snapshot = editing
    val isDefault = original?.id == ExitRoute.DEFAULT
    val catalog = ServiceCatalog.read(snapshot.catalog)
    val eligible =
        snapshot.connections.filter { c ->
            snapshot.subscriptions.none {
                it.id == c.source && it.expired(System.currentTimeMillis() / 1000)
            }
        }
    val users = eligible.map { it.id to snapshot.display(it) }
    val current = original?.items.orEmpty()
    val services = current.filter { it.kind == "service" }.map { it.name }.toMutableSet()
    val apps = current.filter { it.kind == "android" }.map { it.name }.toMutableSet()
    val unresolved = current.filter { it.kind == "windows" }.toMutableList()
    val body = column()
    val name =
        if (!isDefault)
            body.field("Название группы", "Например, Видео", original?.name.orEmpty(), 80)
        else null
    val always =
        CheckBox(this).apply {
            text = "Всегда напрямую · приложение важнее сайта"
            setTextColor(Text)
            isChecked = original?.alwaysDirect == true
        }
    val paused =
        CheckBox(this).apply {
            text = "Приостановить передачу по этому правилу"
            setTextColor(Text)
            isChecked = original?.paused == true
        }
    val domainInput =
        if (!isDefault) {
            body.section("Что направить")
            val serviceNames = body.add(label("", 14, Mint), top = 8)
            fun showServices() {
                serviceNames.text =
                    services.joinToString { catalog.get(it).name }.ifEmpty { "Сервисы не выбраны" }
            }
            showServices()
            body.add(
                button("Выбрать сервисы") {
                    pick("Сервисы", catalog.services.map { it.id to it.name }, services) { selected
                        ->
                        services.clear()
                        services += selected
                        showServices()
                    }
                },
                top = 7,
            )
            body.add(
                button("Посмотреть состав наборов", false, Mint) { showCatalog(catalog, false) },
                top = 5,
            )
            val appNames = body.add(label("", 14, Soft), top = 9)
            fun showApps() {
                appNames.text =
                    apps.joinToString { installed[it] ?: it }.ifEmpty { "Приложения не выбраны" }
            }
            showApps()
            val packages =
                installed.entries
                    .sortedBy { it.value.lowercase() }
                    .map { it.key to (it.value + "\n" + it.key) } +
                    apps.filter { it !in installed }.map { it to "$it (не установлено)" }
            body.add(
                button("Выбрать приложения") {
                    pick("Приложения Android", packages, apps) { selected ->
                        apps.clear()
                        apps += selected
                        showApps()
                    }
                },
                top = 8,
            )
            for (item in unresolved.toList()) {
                val row = body.add(button("Сопоставить " + item.name, false, Mint) {}, top = 6)
                row.setOnClickListener {
                    pick("Вместо " + item.name, packages, emptyList(), true) { answer ->
                        apps += answer.single()
                        unresolved.remove(item)
                        row.visibility = View.GONE
                        showApps()
                    }
                }
            }
            body.add(always, top = 10)
            body
                .field(
                    "Домены с поддоменами",
                    "По одному в строке",
                    current.filter { it.kind == "domain" }.joinToString("\n") { it.name },
                    65536,
                    InputType.TYPE_CLASS_TEXT or
                        InputType.TYPE_TEXT_FLAG_MULTI_LINE or
                        InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS,
                )
                .apply {
                    setSingleLine(false)
                    minLines = 2
                    maxLines = 6
                }
        } else null
    body.section("Через что подключаться")
    var target = original?.target ?: "active"
    var reference = original?.ref
    var pool = snapshot.pools.find { it.id == reference }
    var members = pool?.members.orEmpty()
    var pin = pool?.pin
    var country = pool?.country
    var failure = original?.failure ?: "stop"
    var backup = original?.backup
    val targetButton = body.add(button("") {}, top = 9)
    val poolFields = body.add(column())
    val poolName =
        poolFields.field("Название общей группы", "Например, Европа", pool?.name.orEmpty(), 80)
    val poolMembers = poolFields.add(label("", 14, Soft), top = 8)
    val chooseServers = poolFields.add(button("Выбрать серверы") {}, top = 7)
    val pinButton = poolFields.add(button("") {}, top = 7)
    val impact = poolFields.add(label("", 14, Mint), top = 6)
    val failureButton = body.add(button("") {}, top = 8)
    val note = body.add(label("", 14, Soft), top = 10)
    body.add(paused, top = 10)

    fun refresh() {
        targetButton.text =
            when (target) {
                "active" -> "Активный профиль · " + (snapshot.current?.name ?: "не выбран")
                "direct" -> "Напрямую"
                "profile" -> snapshot.display(eligible.find { it.id == reference })
                else -> pool?.name ?: "VPN · новая группа серверов"
            }
        poolFields.visibility = if (target == "pool") View.VISIBLE else View.GONE
        poolMembers.text =
            members
                .joinToString { key -> eligible.find { it.id == key }?.name ?: "Недоступен" }
                .ifEmpty { "Нет разрешённых серверов" }
        pinButton.text =
            when {
                pin != null ->
                    "Закреплён · " + (eligible.find { it.id == pin }?.name ?: "Недоступен")
                country != null -> "Только " + (Status(countryCode = country).country ?: country)
                else -> "Автовыбор"
            }
        val affected = snapshot.allGroups.filter { it.target == "pool" && it.ref == pool?.id }
        impact.text =
            if (affected.isEmpty()) ""
            else "Изменения затронут " + affected.joinToString { it.name }
        failureButton.visibility = if (target == "direct") View.GONE else View.VISIBLE
        failureButton.text =
            when (failure) {
                "backup" -> "Резерв · " + snapshot.display(eligible.find { it.id == backup })
                "direct" -> "При отказе идти напрямую"
                "immediate" -> "Немедленная остановка при обрыве"
                else -> "Только выбранные серверы, затем остановка"
            }
        note.text =
            when {
                target == "direct" -> "Будет виден IP обычной сети."
                failure == "direct" -> "При отказе изменится видимый IP."
                failure == "backup" && eligible.find { it.id == backup }?.server?.isProxy == true ->
                    "При сбое будет расходоваться пакет резервного прокси."
                else -> "Передача может прерваться при смене сервера."
            }
        targetButton.isEnabled = !always.isChecked
        paused.isEnabled = !always.isChecked
    }

    targetButton.setOnClickListener {
        val choices =
            listOf(
                "direct" to "Напрямую",
                "active" to "Активный профиль",
                "new" to "VPN · новая группа серверов",
            ) +
                snapshot.pools.map { ("pool/" + it.id) to ("Группа · " + it.name) } +
                users.map { ("profile/" + it.first) to it.second }
        val active =
            if (target == "pool" && reference == null) "new"
            else if (reference != null) target + "/" + reference else target
        pick("Назначение", choices, listOf(active), true) { answer ->
            val result = answer.single()
            target = if (result == "new") "pool" else result.substringBefore('/')
            reference = result.substringAfter('/', "").ifEmpty { null }
            pool = snapshot.pools.find { it.id == reference }
            poolName.setText(pool?.name ?: name?.text?.toString().orEmpty())
            members = pool?.members.orEmpty()
            pin = pool?.pin
            country = pool?.country
            refresh()
        }
    }
    always.setOnCheckedChangeListener { _, yes ->
        if (yes) {
            target = "direct"
            reference = null
            paused.isChecked = false
        }
        refresh()
    }
    chooseServers.setOnClickListener {
        pick("Разрешённые серверы", users, members) { answer ->
            members = answer
            refresh()
        }
    }
    pinButton.setOnClickListener {
        val permitted = eligible.filter { it.id in members }
        val options =
            listOf("auto" to "Автовыбор") +
                permitted
                    .mapNotNull { it.country }
                    .distinct()
                    .map { code ->
                        ("country/" + code) to
                            ("Только " + (Status(countryCode = code).country ?: code))
                    } +
                permitted.map { ("server/" + it.id) to ("Закрепить · " + snapshot.display(it)) }
        val currentLock = pin?.let { "server/$it" } ?: country?.let { "country/$it" } ?: "auto"
        pick("Выбор выхода", options, listOf(currentLock), true) { answer ->
            val result = answer.single()
            pin = result.takeIf { it.startsWith("server/") }?.substringAfter('/')
            country = result.takeIf { it.startsWith("country/") }?.substringAfter('/')
            refresh()
        }
    }
    failureButton.setOnClickListener {
        val options =
            listOf(
                "stop" to "Только разрешённые серверы, затем остановка",
                "immediate" to "Остановить сразу при обрыве",
                "direct" to "Напрямую · изменится ваш IP",
            ) + users.map { ("backup/" + it.first) to ("Резерв · " + it.second) }
        pick("При отказе", options, listOf(backup?.let { "backup/$it" } ?: failure), true) { answer
            ->
            failure = answer.single().substringBefore('/')
            backup = answer.single().substringAfter('/', "").ifEmpty { null }
            refresh()
        }
    }
    refresh()
    form(
        if (isDefault) "Остальной трафик"
        else if (original == null) "Новый маршрут" else "Изменить маршрут",
        body,
        "Проверить изменения",
    ) {
        val title =
            if (isDefault) requireNotNull(original).name
            else name?.text?.toString()?.trim().orEmpty()
        if (
            title.isEmpty() ||
                snapshot.groups.any { it.name.equals(title, true) && it.id != original?.id }
        )
            throw DisplayIssue("Укажите уникальное название маршрута.")
        val manual =
            try {
                domainInput
                    ?.text
                    ?.toString()
                    .orEmpty()
                    .lines()
                    .filter { it.isNotBlank() }
                    .map { RouteMember("domain", domain(it)) }
            } catch (_: Exception) {
                throw DisplayIssue("Проверьте домены. Укажите по одному сайту в строке.")
            }
        val items =
            (services.map { RouteMember("service", it) } +
                    manual +
                    apps.map { RouteMember("android", it) } +
                    unresolved)
                .distinct()
        if (!isDefault && items.isEmpty())
            throw DisplayIssue("Добавьте сервис, домен или приложение.")
        if (always.isChecked && (manual.isNotEmpty() || services.isNotEmpty()))
            throw DisplayIssue("Правило «Всегда напрямую» действует только для приложений.")
        var next = snapshot
        if (target == "pool") {
            val label = poolName.text.toString().trim()
            if (
                label.isEmpty() ||
                    snapshot.pools.any { it.name.equals(label, true) && it.id != pool?.id }
            )
                throw DisplayIssue(
                    "Назовите группу серверов. У двух наборов должны быть разные названия."
                )
            if (members.isEmpty() || members.none { key -> eligible.any { it.id == key } })
                throw DisplayIssue("Отметьте хотя бы один доступный сервер.")
            if (
                pin != null && pin !in members ||
                    country != null && eligible.none { it.id in members && it.country == country }
            )
                throw DisplayIssue("Закрепление недоступно. Укажите замену вручную.")
            val replacement = ServerPool(label, members, pool?.id ?: newId(), pin, country)
            reference = replacement.id
            next = next.copy(pools = next.pools.filterNot { it.id == replacement.id } + replacement)
        } else if (target == "profile" && eligible.none { it.id == reference })
            throw DisplayIssue("Выберите доступный профиль.")
        if (target == "direct") {
            failure = "stop"
            backup = null
        }
        if (
            failure == "backup" &&
                (eligible.none { it.id == backup } ||
                    target == "pool" && backup in members ||
                    target == "profile" && reference == backup ||
                    target == "active" && snapshot.activeId == backup)
        )
            throw DisplayIssue("Укажите резерв, отличный от основного выхода.")
        val item =
            RouteGroup(
                title,
                items,
                original?.id ?: newId(),
                target,
                reference,
                failure,
                backup,
                paused.isChecked,
                always.isChecked,
            )
        next =
            if (isDefault) next.copy(rest = item)
            else
                next.copy(
                    groups =
                        if (original == null) next.groups + item
                        else next.groups.map { if (it.id == item.id) item else it }
                )
        reviewRoutes(next.copy(single = false), item.id)
    }
}
