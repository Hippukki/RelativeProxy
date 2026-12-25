// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.widget.LinearLayout

/**
 * Показать маршрут по умолчанию и оба списка исключений.
 *
 * @param body Контейнер экрана.
 */
internal fun Main.renderRoutes(body: LinearLayout) =
    with(body) {
        if (data.allGroups.any { it.paused }) {
            note(
                "Приостановлены группы «" +
                    data.allGroups.filter { it.paused }.joinToString("», «") +
                    "»."
            )
            add(button("Выбрать замену", true) { navigate(PROFILES_PAGE) }, top = 12)
            return@with
        }
        note(
            "Приоритет у самого точного домена, затем у приложения. Для остальных соединений действует маршрут по умолчанию."
        )
        item("По умолчанию", if (plan.defaultProxy) "Через прокси" else "Напрямую", true) {
            if (editable())
                secureDialog(
                    AlertDialog.Builder(this@renderRoutes).setTitle("Остальной трафик").setItems(
                        arrayOf("Через прокси", "Напрямую")
                    ) { _, i ->
                        save(data.withRules(plan.copy(defaultProxy = i == 0)))
                    }
                )
        }
        for (proxy in listOf(true, false)) {
            section(if (proxy) "Через прокси" else "Напрямую")
            val buttons = add(row(), top = 9)
            buttons.add(
                button("+  Сайт", false, Mint) { if (editable()) addDomain(proxy) },
                0,
                weight = 1f,
            )
            buttons.add(
                button("+  Приложение", false, Mint) {
                    if (editable()) selectApplication(proxy, null)
                },
                0,
                left = 8,
                weight = 1.2f,
            )
            for (entry in plan.items.filter { it.proxy == proxy }) {
                val title = installed[entry.name] ?: entry.name
                val subtitle =
                    when (entry.kind) {
                        "domain" -> "Домен и поддомены"
                        "windows" -> "Выберите приложение Android"
                        else -> entry.name
                    }
                item(title, subtitle) { if (editable()) showRuleActions(title, entry) }
            }
        }
        note(
            "Нажмите на правило, чтобы изменить маршрут. Если домен неизвестен, применяется правило приложения. Если приложение определить не удалось, а для части приложений задан прокси, соединение без доменного правила пойдёт через прокси."
        )
    }

/**
 * Открыть меню действий с правилом.
 *
 * @param title Отображаемое имя.
 * @param entry Выбранное правило.
 */
private fun Main.showRuleActions(title: String, entry: Rule) {
    val move = if (entry.proxy) "Перенести в «Напрямую»" else "Перенести в «Через прокси»"
    val actions = mutableListOf(move, "Удалить")
    if (entry.kind != "domain") actions.add("Выбрать приложение")
    secureDialog(
        AlertDialog.Builder(this).setTitle(title).setItems(actions.toTypedArray()) { _, action ->
            when (action) {
                0 -> changeRule(entry.copy(proxy = !entry.proxy))
                1 -> save(data.withRules(plan.copy(items = plan.items - entry)))
                else -> selectApplication(entry.proxy, entry)
            }
        }
    )
}

/**
 * Запросить подтверждение переноса и сохранить изменение.
 *
 * @param rule Новое правило.
 * @param previous Заменяемое правило.
 */
private fun Main.changeRule(rule: Rule, previous: Rule? = null) {
    val change =
        try {
            plan.change(rule, previous)
        } catch (e: IllegalArgumentException) {
            say("Можно сохранить до ${Rules.LIMIT} правил.")
            return
        }
    val next = data.withRules(change.rules)
    if (change.changesRoute) confirm("Изменить маршрут?", rule.name, "Перенести") { save(next) }
    else save(next)
}

/**
 * Запросить домен и добавить нормализованное правило.
 *
 * @param proxy Признак подключения через прокси.
 */
private fun Main.addDomain(proxy: Boolean) {
    val fields = column()
    val field = fields.field("Домен или ссылка", "example.org", "", 2048)
    form(if (proxy) "Через прокси" else "Напрямую", fields, "Добавить") {
        val domainName =
            try {
                domain(field.text.toString())
            } catch (e: Exception) {
                throw DisplayIssue("Нужен домен сайта, например example.org.")
            }
        changeRule(Rule("domain", domainName, proxy))
    }
}

/**
 * Предложить выбор установленной программы.
 *
 * @param proxy Признак проксирования.
 * @param previous Заменяемое правило.
 */
private fun Main.selectApplication(proxy: Boolean, previous: Rule?) {
    val list = installed.entries.sortedBy { it.value.lowercase() }
    secureDialog(
        AlertDialog.Builder(this)
            .setTitle(previous?.name ?: "Приложение Android")
            .setItems(list.map { it.value + "\n" + it.key }.toTypedArray()) { _, index ->
                try {
                    changeRule(Rule("android", list[index].key, proxy), previous)
                } catch (e: Exception) {
                    say("Пакет недоступен.")
                }
            }
            .setNegativeButton("Отмена", null)
    )
}
