// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.view.View
import android.widget.LinearLayout

/**
 * Состав, закрепление и список потребителей одного набора выходов.
 *
 * @param body Контейнер полей редактора.
 * @property screen Источник диалогов выбора.
 * @property snapshot Ревизия настроек на момент открытия формы.
 * @property available Допустимые серверы по постоянным ключам.
 * @property options Названия подключений с источниками.
 */
internal class ServerPoolEditor(
    private val screen: Main,
    body: LinearLayout,
    private val snapshot: ClientSettings,
    private val available: Map<String, ConnectionRecord>,
    private val options: List<Pair<String, String>>,
) {
    /** Исходная группа, если пользователь редактирует ранее заданный набор. */
    private var original: ServerPool? = null

    /** Отмеченные ключи подключений. */
    private var members = emptyList<String>()

    /** Явный выбор одного сервера либо отсутствие ограничения. */
    private var pin: String? = null

    /** Закреплённая страна, взаимно исключающая выбор одного сервера. */
    private var country: String? = null

    /** Блок полей, видимый только при назначении группы серверов. */
    private val content = body.add(screen.column())

    /** Название набора, общее для нескольких маршрутов. */
    private val name = content.field("Название общей группы", "Например, Европа", "", 80)

    /** Состав набора с пояснением для отозванных профилей. */
    private val names = content.add(screen.label("", 14, Soft), top = 8)

    /** Типы отмеченных серверов и риск расхода платного пакета до подтверждения. */
    private val composition = content.add(screen.label("", 13, Soft), top = 4)

    init {
        content.add(
            screen.link("Выбрать серверы", R.drawable.ic_box) { chooseServers() },
            Auto,
            top = 2,
        )
    }

    /** Команда перехода между ручным выбором, страной и автоматическим режимом. */
    private val pinButton = content.add(screen.button("") { choosePin() }, top = 7)

    /** Перечень маршрутов, которые используют этот набор. */
    private val impact = content.add(screen.label("", 13, Amber), top = 6)

    /** Показать редактор только для соответствующего назначения. */
    fun show(enabled: Boolean) {
        content.visibility = if (enabled) View.VISIBLE else View.GONE
    }

    /** Загрузить атомарно состав и оба вида закреплений исходной группы. */
    fun edit(pool: ServerPool?, suggestion: String) {
        original = pool
        members = pool?.members.orEmpty()
        pin = pool?.pin
        country = pool?.country
        name.setText(pool?.name ?: suggestion)
        val affected = snapshot.allGroups.filter { it.target == "pool" && it.ref == pool?.id }
        impact.text =
            if (affected.isEmpty()) ""
            else "Изменения затронут " + affected.joinToString { it.name }
        impact.visibility = if (affected.size > 1) View.VISIBLE else View.GONE
        refresh()
    }

    /** Не обещать платный маршрут, когда закрепление исключило все прокси. */
    private fun describeSelection() {
        val candidates = members.mapNotNull(available::get)
        val proxies = candidates.filter { it.server.isProxy }
        val title =
            when {
                candidates.isEmpty() -> "Серверы не выбраны"
                proxies.isEmpty() -> "VPN"
                proxies.size == candidates.size -> "Прокси"
                else -> "VPN и прокси"
            }
        val paid =
            proxies.any {
                (pin == null || it.id == pin) && (country == null || country == it.country)
            }
        composition.setTextColor(if (paid) Amber else Soft)
        composition.text =
            when {
                !paid -> title
                pin != null -> "$title · закреплённый прокси расходует пакет"
                else -> "$title · автовыбор может расходовать пакет"
            }
    }

    /** Отразить текущее ограничение и доступные названия. */
    private fun refresh() {
        describeSelection()
        names.text =
            members
                .joinToString { available[it]?.name ?: "Недоступен" }
                .ifEmpty { "Нет разрешённых серверов" }
        pinButton.text =
            when {
                pin != null -> "Закреплён · " + (available[pin]?.name ?: "Недоступен")
                country != null -> "Только " + (Status(countryCode = country).country ?: country)
                else -> "Автовыбор"
            }
    }

    /** Смена состава не отменяет закрепление без согласия пользователя. */
    private fun chooseServers() {
        screen.pick("Разрешённые серверы", options, members) { chosen ->
            members = chosen
            refresh()
        }
    }

    /** Предложить только страны и серверы текущего набора. */
    private fun choosePin() {
        val selected = members.toSet()
        val candidates = available.values.filter { it.id in selected }
        val countries =
            candidates
                .mapNotNull { it.country }
                .distinct()
                .map { code ->
                    "country/$code" to ("Только " + (Status(countryCode = code).country ?: code))
                }
        val servers =
            candidates.map { ("server/" + it.id) to ("Закрепить · " + snapshot.display(it)) }
        val choices = listOf("auto" to "Автовыбор") + countries + servers
        val current = pin?.let { "server/$it" } ?: country?.let { "country/$it" } ?: "auto"
        screen.pick("Выбор выхода", choices, listOf(current), true) { answer ->
            val choice = answer.single()
            pin = choice.takeIf { it.startsWith("server/") }?.substringAfter('/')
            country = choice.takeIf { it.startsWith("country/") }?.substringAfter('/')
            refresh()
        }
    }

    /** Проверить название, доступность и закрепление до создания итоговой записи. */
    fun read(): ServerPool {
        val title = name.text.toString().trim()
        val duplicate = snapshot.pools.any { it.name.equals(title, true) && it.id != original?.id }
        if (title.isEmpty() || duplicate)
            throw DisplayIssue(
                "Назовите группу серверов. У двух наборов должны быть разные названия."
            )

        val candidates = members.mapNotNull(available::get)
        if (candidates.isEmpty()) throw DisplayIssue("Отметьте хотя бы один доступный сервер.")
        val serverMissing = pin != null && pin !in members
        val countryMissing = country != null && candidates.none { it.country == country }
        if (serverMissing || countryMissing)
            throw DisplayIssue("Закрепление недоступно. Укажите замену вручную.")
        return ServerPool(title, members, original?.id ?: newId(), pin, country)
    }
}
