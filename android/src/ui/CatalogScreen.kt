// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Intent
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
    val notes = mutableListOf<String>()
    val candidate =
        try {
            index.propose(before, notes)
        } catch (error: Exception) {
            say(
                (error as? DisplayIssue)?.message
                    ?: "Наборы несовместимы. Сохранены прежние назначения."
            )
            return
        }
    if (candidate == before.catalog) {
        info(
            "Назначения без изменений",
            notes.joinToString("\n").ifBlank { "Состав выбранных сервисов не изменился." },
        )
        return
    }
    menu(
        "Назначения · ${index.release.tag}",
        listOf(
            "Сравнить изменения" to
                {
                    if (data.revision != before.revision) compareRelease(catalogs.directory)
                    else
                        reviewRoutes(
                            before.copy(catalog = candidate, previousCatalog = before.catalog)
                        )
                },
            "Отложить" to {},
            "Отклонить этот выпуск" to
                {
                    runCatching { catalogs.configure(dismiss = index.release.tag) }
                        .onFailure { say("Не удалось сохранить выбор.") }
                    Unit
                },
        ),
        (notes + "Правила сохранятся до подтверждения. Пересечения потребуют выбора.").joinToString(
            "\n"
        ),
    )
}
