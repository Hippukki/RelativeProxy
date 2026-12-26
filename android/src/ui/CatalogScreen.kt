// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.content.Intent
import android.widget.ScrollView
import java.text.DateFormat
import java.util.Date

/** Поиск по выпуску и локальным наборам с просмотром состава до назначения. */
internal fun Main.browseCatalog(index: CatalogDirectory, catalog: ServiceCatalog) {
    pick("Состав набора", index.choices(catalog), emptyList(), true) { keys ->
        runCatching { index.describe(keys.single(), catalog) }
            .onSuccess { info("Состав набора", it) }
            .onFailure { say("Не удалось открыть выбранный набор.") }
    }
}

/** Показывает отдельно поиск, сохранённый состав и версию действующего VPN. */
internal fun Main.showCatalog() {
    val index = catalogs.directory
    val current = applied
    val details = buildString {
        if (Tunnel.state.running) appendLine("В сеансе · " + ServiceCatalog.versions(current))
        appendLine("Сохранено · " + ServiceCatalog.versions(data))
        appendLine("Поиск · " + index.release.tag)
        val checked =
            if (catalogs.success == 0L) "ещё не было"
            else
                DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT)
                    .format(Date(catalogs.success * 1000))
        if (catalogs.success > 0) appendLine("Успешная проверка · $checked")
        append(if (catalogs.busy) "Проверяем выпуск…" else catalogs.result)
    }
    val actions = mutableListOf<Pair<String, () -> Unit>>()
    actions +=
        "Поиск по каталогу и состав наборов" to
            {
                browseCatalog(index, ServiceCatalog.read(data.catalog))
            }
    actions += "Сравнить назначения" to { compareRelease(index) }
    actions += "Проверить сейчас" to { refreshCatalog(true) }
    actions +=
        (if (catalogs.auto) "Автообновление раз в сутки · вкл." else "Автообновление · выкл.") to
            {
                runCatching { catalogs.configure(auto = !catalogs.auto) }
                    .onFailure { say("Не удалось записать настройку.") }
                showCatalog()
            }
    if (data.previousCatalog != null)
        actions +=
            "Откатить назначения…" to
                {
                    runCatching {
                            val combined =
                                ServiceCatalog.read(data.catalog)
                                    .merge(ServiceCatalog.read(data.previousCatalog))
                            reviewRoutes(data.copy(catalog = combined, previousCatalog = null))
                        }
                        .onFailure {
                            say(
                                (it as? DisplayIssue)?.message
                                    ?: "Не удалось восстановить назначения."
                            )
                        }
                    Unit
                }
    if (catalogs.canRollback)
        actions +=
            "Откатить выпуск поиска…" to
                {
                    confirm(
                        "Вернуть предыдущий выпуск?",
                        "Назначения сохранятся. Этот выпуск больше не будет установлен автоматически.",
                        "Откатить",
                    ) {
                        kotlin.concurrent.thread(name = "catalog-rollback") {
                            val ok = runCatching { catalogs.rollback() }.isSuccess
                            runOnUiThread {
                                if (!isDestroyed && !isFinishing) {
                                    if (ok) showCatalog()
                                    else say("Предыдущий выпуск недоступен или проверка ещё идёт.")
                                }
                            }
                        }
                    }
                }
    actions +=
        "Импорт локального JSON" to
            {
                runCatching {
                        startActivityForResult(
                            Intent(Intent.ACTION_OPEN_DOCUMENT).apply {
                                type = "*/*"
                                addCategory(Intent.CATEGORY_OPENABLE)
                            },
                            REQUEST_CATALOG,
                        )
                    }
                    .onFailure { say("Не удалось открыть список файлов.") }
                Unit
            }
    menu("Каталог V2Fly", actions, details)
}

/**
 * Объясняет несовместимости до общего просмотра последствий. Отсрочка не меняет ни один маршрут.
 */
internal fun Main.compareRelease(index: CatalogDirectory) {
    val before = data
    val update =
        try {
            index.propose(before)
        } catch (error: Exception) {
            say(
                (error as? DisplayIssue)?.message
                    ?: "Наборы несовместимы. Сохранены прежние назначения."
            )
            return
        }
    if (!update.hasComplete && !update.hasPartial) {
        info(
            "Нет изменений для применения",
            update.notes.joinToString("\n").ifBlank { "Состав выбранных сервисов не изменился." },
        )
        return
    }

    fun compare(includePartial: Boolean) {
        if (data.revision != before.revision) {
            compareRelease(catalogs.directory)
            return
        }
        try {
            val catalog = update.build(includePartial)
            reviewRoutes(before.copy(catalog = catalog, previousCatalog = before.catalog))
        } catch (error: DisplayIssue) {
            say(error.message.orEmpty())
        }
    }

    val actions = mutableListOf<Pair<String, () -> Unit>>()
    if (update.hasComplete) {
        val label = if (update.hasPartial) "Только полные наборы" else "Сравнить изменения"
        actions += label to { compare(false) }
    }
    if (update.hasPartial) {
        val label =
            if (update.hasComplete) "Сравнить также частичные наборы"
            else "Сравнить частичное покрытие"
        actions += label to { compare(true) }
    }
    actions += "Отложить" to {}
    actions +=
        "Отклонить этот выпуск" to
            {
                runCatching { catalogs.configure(dismiss = index.release.tag) }
                    .onFailure { say("Не удалось сохранить выбор.") }
                Unit
            }
    val message = buildString {
        if (update.hasPartial)
            appendLine(
                "Условия regexp и keyword не действуют. Сравнение учитывает только поддерживаемые адреса."
            )
        for (note in update.notes) appendLine(note)
        append("Правила сохранятся до подтверждения. Пересечения потребуют выбора.")
    }
    menu("Назначения · ${index.release.tag}", actions, message)
}

/** Сводка и полный список используют один и тот же уже проверенный черновик. */
internal fun Main.confirmCatalog(
    impact: CatalogImpact,
    message: String,
    action: String,
    accept: () -> Unit,
) {
    val content = column()
    content.setPadding(dp(18), 0, dp(18), dp(12))
    if (impact.risks > 0)
        content.add(label("Проверьте смену выхода · ${impact.risks}", 15, Amber, true), top = 6)
    for (example in impact.summary) content.add(label(example, 14, Text), top = 10)
    content.item(
        "Все изменения",
        "Добавлено · ${impact.added}    Удалено · ${impact.removed}",
        accent = true,
    ) {
        info("Изменения каталога", impact.details.joinToString("\n"))
    }
    content.add(label(message.trim(), 14, Soft), top = 14)
    secureDialog(
        AlertDialog.Builder(this)
            .setTitle("Перед применением")
            .setView(ScrollView(this).apply { addView(content) })
            .setNegativeButton("Отмена", null)
            .setPositiveButton(action) { _, _ -> accept() }
    )
}
