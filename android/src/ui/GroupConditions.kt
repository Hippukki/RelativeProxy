// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.text.InputType
import android.view.View
import android.widget.CheckBox
import android.widget.LinearLayout
import android.widget.TextView

/**
 * Условия явного маршрута. Общий маршрут этих полей не имеет.
 *
 * @param group Редактируемая группа или отсутствие при создании.
 * @property screen Владелец диалогов выбора и доступных приложений.
 * @property body Контейнер полей редактора.
 * @property catalog Состав наборов на момент открытия.
 */
internal class GroupConditions(
    private val screen: Main,
    private val body: LinearLayout,
    private val catalog: ServiceCatalog,
    group: RouteGroup?,
) {
    /** Удерживаем версию, которую пользователь видел при выборе. */
    private val directory = catalogs.directory

    /** Передаём выбранные условия в предварительный просмотр. */
    fun pin(draft: ClientSettings) = directory.pin(draft)

    /** Название редактируемого маршрута. */
    val name = body.field("Название группы", "Например, Видео", group?.name.orEmpty(), 80)

    /** Исходные элементы группы, включая записи другой платформы. */
    private val original = group?.items.orEmpty()

    /** Выбранные ключи наборов сервисов. */
    private val services = names("service").toMutableSet()

    /** Выбранные имена пакетов. */
    private val applications = names("android").toMutableSet()

    /** Неактивные программы Windows, ещё не заменённые пользователем. */
    private val unresolved = original.filter { it.kind == "windows" }.toMutableList()

    /** Прямой выход приложения с приоритетом выше доменного правила. */
    val alwaysDirect =
        CheckBox(screen).apply {
            text = "Всегда напрямую · приложение важнее сайта"
            setTextColor(Text)
            isChecked = group?.alwaysDirect == true
        }

    /** Поле доменов с сохранением переноса строк при редактировании. */
    private val domains = addFields()

    /** Получить исходные условия одного типа. */
    private fun names(kind: String) = original.filter { it.kind == kind }.map { it.name }

    /** Показать заполненные дополнительные условия и оставить пустые поля свёрнутыми. */
    private fun addFields() =
        with(screen) {
            addServices()
            val extras = body.add(if (largeText) column() else row())
            addApplications(extras)
            val domainBox = body.add(column())
            val initial =
                names("domain") + names("full").map { "full:$it" } + names("tld").map { "tld:$it" }
            val input =
                domainBox
                    .field(
                        "Домены · full: для точного хоста",
                        "По одному в строке",
                        initial.joinToString("\n"),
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
            domainBox.visibility = if (initial.isEmpty()) View.GONE else View.VISIBLE
            extras.add(
                link("Свои домены", R.drawable.ic_plus) {
                    domainBox.visibility = View.VISIBLE
                    input.requestFocus()
                },
                if (largeText) Full else 0,
                weight = if (largeText) 0f else 1f,
            )
            body.add(alwaysDirect, top = 5)
            input
        }

    /** Синхронизировать видимые флажки и общий поиск без записи промежуточного выбора. */
    private fun addServices() =
        with(screen) {
            val checks = mutableMapOf<String, CheckBox>()
            val options = directory.choices(catalog)
            val titles = options.toMap()
            val header = body.add(row(), top = 8)
            header.add(label("Сервисы", 16, Text, true), 0, weight = 1f)
            header.add(link("Состав") { browseCatalog(directory, catalog) }, Auto)
            val list = body.add(column())
            val selection = body.add(label("", 13, Mint))

            /** Не скрывать выбранные элементы расширенного каталога. */
            fun refresh() {
                checks.forEach { (key, box) -> box.isChecked = key in services }
                val extra = services.filterNot { it in checks }
                selection.text = extra.joinToString { key -> titles.getValue(key) }
                selection.visibility = if (extra.isEmpty()) View.GONE else View.VISIBLE
            }

            header.add(
                iconAction(R.drawable.ic_search, "Поиск сервисов") {
                    pick("Сервисы", options, services) { chosen ->
                        services.clear()
                        services += chosen
                        refresh()
                    }
                },
                dp(48),
                dp(48),
            )
            addServiceChecks(list, directory.shortcuts(catalog), checks)
            refresh()
        }

    /** Первые сервисы доступны сразу, весь каталог открывается из строки поиска. */
    private fun addServiceChecks(
        list: LinearLayout,
        options: List<Pair<String, String>>,
        checks: MutableMap<String, CheckBox>,
    ) =
        with(screen) {
            val columns = if (largeText) 1 else 2
            for (pair in options.take(6).chunked(columns)) {
                val line = list.add(row())
                for ((key, title) in pair) {
                    val toggle =
                        CheckBox(this).apply {
                            text = title
                            setTextColor(Text)
                            textSize = 14f
                            minHeight = dp(44)
                            isChecked = key in services
                            setOnCheckedChangeListener { _, checked ->
                                if (checked) services += key else services -= key
                            }
                        }
                    line.add(toggle, 0, weight = 1f)
                    checks[key] = toggle
                }
            }
        }

    /** Предложить установленные пакеты и сохранить прежние записи для удалённых приложений. */
    private fun addApplications(extras: LinearLayout) =
        with(screen) {
            val summary = body.add(label("", 14, Soft), top = 9)
            val packages =
                installed.entries
                    .sortedBy { it.value.lowercase() }
                    .map { it.key to (it.value + "\n" + it.key) } +
                    applications.filterNot { it in installed }.map { it to "$it (не установлено)" }
            refreshApplications(summary)
            extras.add(
                link("Приложения", R.drawable.ic_home) {
                    pick("Приложения Android", packages, applications) { chosen ->
                        applications.clear()
                        applications += chosen
                        refreshApplications(summary)
                    }
                },
                if (largeText) Full else 0,
                weight = if (largeText) 0f else 1f,
            )

            for (item in unresolved.toList()) {
                val choice = body.add(button("Сопоставить " + item.name, color = Mint) {}, top = 6)
                choice.setOnClickListener {
                    pick("Вместо " + item.name, packages, emptyList(), true) { answer ->
                        applications += answer.single()
                        unresolved.remove(item)
                        choice.visibility = View.GONE
                        refreshApplications(summary)
                    }
                }
            }
        }

    /** Показывать понятное имя вместо служебного идентификатора, когда приложение установлено. */
    private fun refreshApplications(summary: TextView) {
        summary.text = applications.joinToString { screen.installed[it] ?: it }
        summary.visibility = if (applications.isEmpty()) View.GONE else View.VISIBLE
        alwaysDirect.visibility =
            if (applications.isNotEmpty() || unresolved.isNotEmpty() || alwaysDirect.isChecked)
                View.VISIBLE
            else View.GONE
    }

    /** Проверить домены, не включая пользовательский ввод в текст ошибки. */
    private fun manualSites(): List<RouteMember> =
        try {
            domains.text
                .toString()
                .lineSequence()
                .filter { it.isNotBlank() }
                .map {
                    when {
                        it.startsWith("full:") ->
                            RouteMember("full", domain(it.removePrefix("full:")))
                        it.startsWith("tld:") && it.removePrefix("tld:") in names("tld") ->
                            RouteMember("tld", it.removePrefix("tld:"))
                        else -> RouteMember("domain", domain(it))
                    }
                }
                .toList()
        } catch (_: Exception) {
            throw DisplayIssue("Проверьте домены. Укажите по одному сайту в строке.")
        }

    /** Собрать все типы условий без дубликатов до перехода к подтверждению. */
    fun members(): List<RouteMember> {
        val sites = manualSites()
        if (alwaysDirect.isChecked && (sites.isNotEmpty() || services.isNotEmpty()))
            throw DisplayIssue("Правило «Всегда напрямую» действует только для приложений.")
        val items =
            services.map { RouteMember("service", it) } +
                sites +
                applications.map { RouteMember("android", it) } +
                unresolved
        if (items.isEmpty()) throw DisplayIssue("Добавьте сервис, домен или приложение.")
        return items.distinct()
    }
}
