// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.view.View
import android.widget.CheckBox

/**
 * Открыть новый черновик выбора условий и выходов.
 *
 * @param original Редактируемая группа или null при создании.
 */
internal fun Main.editGroup(original: RouteGroup? = null) = GroupEditor(this, original).show()

/**
 * Координирует выбор назначения и поведение при отказе. До подтверждения меняет только поля формы.
 *
 * @property screen Владелец диалога.
 * @property original Правило до редактирования или отсутствие при создании.
 */
private class GroupEditor(private val screen: Main, private val original: RouteGroup?) {
    /** Ревизия, с которой пользователь открыл форму. */
    private val snapshot = screen.editing

    /** У общего маршрута отсутствуют редактируемые условия. */
    private val isDefault = original?.id == ExitRoute.DEFAULT

    /** Не предлагать истёкшие серверы в качестве основного или резервного выхода. */
    private val available = eligibleServers()

    /** Ключи и подписи серверов для всех списков формы. */
    private val options = available.values.map { it.id to snapshot.display(it) }

    /** Прокручиваемая часть редактора. */
    private val body = screen.column()

    /** Условия явного маршрута. */
    private val conditions =
        if (isDefault) null
        else GroupConditions(screen, body, ServiceCatalog.read(snapshot.catalog), original)

    /** Вид назначения текущего черновика. */
    private var target = original?.target ?: "active"

    /** Идентификатор профиля или общего набора. */
    private var reference = original?.ref

    /** Выбранная политика отказа. */
    private var failure = original?.failure ?: "stop"

    /** Резервный выход при явном выборе этой политики. */
    private var backup = original?.backup

    /** Текущее назначение и переход к его изменению. */
    private val targetButton =
        body.run {
            section("Через что подключаться")
            add(screen.button("") { chooseTarget() }, top = 9)
        }

    /** Независимый редактор списка разрешённых серверов. */
    private val pool = ServerPoolEditor(screen, body, snapshot, available, options)

    /** Политика на случай потери выбранного выхода. */
    private val failureButton = body.add(screen.button("") { chooseFailure() }, top = 8)

    /** Пояснение изменения видимого IP или стоимости передачи. */
    private val impact = body.add(screen.label("", 14, Soft), top = 10)

    /** Сохранить правило, временно останавливая его соединения. */
    private val paused =
        body.add(
            CheckBox(screen).apply {
                text = "Приостановить передачу по этому правилу"
                setTextColor(Text)
                isChecked = original?.paused == true
            },
            top = 10,
        )

    /** Показывать исключение и обычные назначения в единой форме. */
    fun show() {
        val title =
            when {
                isDefault -> "Остальной трафик"
                original == null -> "Новый маршрут"
                else -> "Изменить маршрут"
            }
        conditions?.alwaysDirect?.setOnCheckedChangeListener { _, checked ->
            if (checked) {
                target = "direct"
                reference = null
                paused.isChecked = false
            }
            refresh()
        }
        loadPool()
        refresh()
        screen.form(title, body, "Проверить", ::review)
    }

    /** Проверить срок доступа один раз для всех серверов источника. */
    private fun eligibleServers(): Map<String, ConnectionRecord> {
        val now = System.currentTimeMillis() / 1000
        val expired = snapshot.subscriptions.filter { it.expired(now) }.map { it.id }.toSet()
        return snapshot.connections.filterNot { it.source in expired }.associateBy { it.id }
    }

    /** Установить состав общей группы при переходе к другому назначению. */
    private fun loadPool() {
        if (target != "pool") return
        val selected = snapshot.pools.find { it.id == reference }
        pool.edit(selected, conditions?.name?.text?.toString().orEmpty())
    }

    /** Показать выбор и отключить несовместимые с исключением действия. */
    private fun refresh() {
        val locked = conditions?.alwaysDirect?.isChecked == true
        targetButton.isEnabled = !locked
        paused.isEnabled = !locked
        pool.show(target == "pool")
        targetButton.text =
            when (target) {
                "active" -> "Активный профиль · " + (snapshot.current?.name ?: "не выбран")
                "direct" -> "Напрямую"
                "profile" -> snapshot.display(available[reference])
                else -> snapshot.pools.find { it.id == reference }?.name ?: "Новая группа серверов"
            }
        paused.visibility = if (locked) View.GONE else View.VISIBLE
        failureButton.visibility = if (target == "direct") View.GONE else View.VISIBLE
        failureButton.text =
            when (failure) {
                "backup" -> "Резерв · " + snapshot.display(available[backup])
                "direct" -> "При отказе идти напрямую"
                "immediate" -> "Немедленная остановка при обрыве"
                else -> "Только выбранные серверы, затем остановка"
            }
        impact.text =
            when {
                target == "direct" -> "Будет виден IP обычной сети."
                failure == "direct" -> "При отказе изменится видимый IP."
                failure == "backup" && available[backup]?.server?.isProxy == true ->
                    "При сбое будет расходоваться пакет резервного прокси."
                else -> "Передача может прерваться при смене сервера."
            }
    }

    /** Открыть выбор прямого назначения, профиля или общего набора. */
    private fun chooseTarget() {
        val choices =
            listOf(
                "direct" to "Напрямую",
                "active" to "Активный профиль",
                "new" to "Новая группа серверов",
            ) +
                snapshot.pools.map { ("pool/" + it.id) to ("Группа · " + it.name) } +
                options.map { ("profile/" + it.first) to it.second }
        val current =
            when {
                target == "pool" && reference == null -> "new"
                reference != null -> "$target/$reference"
                else -> target
            }
        screen.pick("Назначение", choices, listOf(current), true) { answer ->
            val choice = answer.single()
            target = if (choice == "new") "pool" else choice.substringBefore('/')
            reference = choice.substringAfter('/', "").ifEmpty { null }
            loadPool()
            refresh()
        }
    }

    /** Предложить только явный выбор резерва. */
    private fun chooseFailure() {
        val choices =
            listOf(
                "stop" to "Только разрешённые серверы, затем остановка",
                "immediate" to "Остановить сразу при обрыве",
                "direct" to "Напрямую · изменится ваш IP",
            ) + options.map { ("backup/" + it.first) to ("Резерв · " + it.second) }
        val current = backup?.let { "backup/$it" } ?: failure
        screen.pick("При отказе", choices, listOf(current), true) { answer ->
            failure = answer.single().substringBefore('/')
            backup = answer.single().substringAfter('/', "").ifEmpty { null }
            refresh()
        }
    }

    /** Проверить название только для явной группы. Общий маршрут сохраняет своё имя. */
    private fun groupName(): String {
        if (isDefault) return requireNotNull(original).name
        val title = requireNotNull(conditions).name.text.toString().trim()
        val duplicate = snapshot.groups.any { it.name.equals(title, true) && it.id != original?.id }
        if (title.isEmpty() || duplicate)
            throw DisplayIssue("Укажите уникальное название маршрута.")
        return title
    }

    /** Сформировать проверенную копию с общим набором выходов, если он выбран. */
    private fun readDestination(): ClientSettings {
        if (target == "profile" && reference !in available)
            throw DisplayIssue("Выберите доступный профиль.")
        if (target == "direct") {
            failure = "stop"
            backup = null
        }
        if (failure == "backup" && backup !in available)
            throw DisplayIssue("Выберите доступный резерв.")
        if (target != "pool") return snapshot
        val replacement = pool.read()
        reference = replacement.id
        val remaining = snapshot.pools.filterNot { it.id == replacement.id }
        return snapshot.copy(pools = remaining + replacement)
    }

    /** Передать весь черновик на проверку конфликтов и просмотр последствий. */
    private fun review() {
        val name = groupName()
        val members = conditions?.members().orEmpty()
        val draft = readDestination()
        val group =
            RouteGroup(
                name = name,
                items = members,
                id = original?.id ?: newId(),
                target = target,
                ref = reference,
                failure = failure,
                backup = backup,
                paused = paused.isChecked,
                alwaysDirect = conditions?.alwaysDirect?.isChecked == true,
            )
        if (draft.overlapsBackup(group))
            throw DisplayIssue("Укажите резерв, отличный от основного выхода.")
        val next =
            when {
                isDefault -> draft.copy(rest = group)
                original == null -> draft.copy(groups = draft.groups + group)
                else ->
                    draft.copy(groups = draft.groups.map { if (it.id == group.id) group else it })
            }
        val catalog = if (conditions == null) next.catalog else conditions.pin(next)
        screen.reviewRoutes(next.copy(single = false, catalog = catalog), group.id)
    }
}
