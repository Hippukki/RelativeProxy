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

    /** Разместить элементы в порядке заполнения и вернуть поле ручных правил. */
    private fun addFields() =
        with(screen) {
            body.section("Что направить")
            addServices()
            addApplications()
            body.add(alwaysDirect, top = 10)
            body
                .field(
                    "Домены с поддоменами",
                    "По одному в строке",
                    names("domain").joinToString("\n"),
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
        }

    /** Обновить список выбранных сервисов без повторной загрузки каталога. */
    private fun addServices() =
        with(screen) {
            val summary = body.add(label("", 14, Mint), top = 8)
            /** Показать список выбранных сервисов текущего черновика. */
            fun refresh() {
                summary.text =
                    services.joinToString { catalog.get(it).name }.ifEmpty { "Сервисы не выбраны" }
            }
            refresh()
            body.add(
                button("Выбрать сервисы") {
                    val options = catalog.services.map { it.id to it.name }
                    pick("Сервисы", options, services) { chosen ->
                        services.clear()
                        services += chosen
                        refresh()
                    }
                },
                top = 7,
            )
            body.add(
                button("Посмотреть состав наборов", color = Mint) { showCatalog(catalog, false) },
                top = 5,
            )
        }

    /** Предложить установленные пакеты и сохранить прежние записи для удалённых приложений. */
    private fun addApplications() =
        with(screen) {
            val summary = body.add(label("", 14, Soft), top = 9)
            val packages =
                installed.entries
                    .sortedBy { it.value.lowercase() }
                    .map { it.key to (it.value + "\n" + it.key) } +
                    applications.filterNot { it in installed }.map { it to "$it (не установлено)" }
            refreshApplications(summary)
            body.add(
                button("Выбрать приложения") {
                    pick("Приложения Android", packages, applications) { chosen ->
                        applications.clear()
                        applications += chosen
                        refreshApplications(summary)
                    }
                },
                top = 8,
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
        summary.text =
            applications
                .joinToString { screen.installed[it] ?: it }
                .ifEmpty { "Приложения не выбраны" }
    }

    /** Проверить домены, не включая пользовательский ввод в текст ошибки. */
    private fun manualSites(): List<RouteMember> =
        try {
            domains.text
                .toString()
                .lineSequence()
                .filter { it.isNotBlank() }
                .map { RouteMember("domain", domain(it)) }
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
