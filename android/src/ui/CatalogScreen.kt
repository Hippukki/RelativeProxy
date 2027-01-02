// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.net.Uri
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import java.io.ByteArrayOutputStream
import java.text.DateFormat
import java.util.Date
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Каталог поиска обновляется независимо от закреплённых в правилах наборов. */
internal suspend fun Client.showCatalog() {
    withContext(Dispatchers.IO) { catalogs.directory }
    sheets.show("Каталог сервисов", "Закрыть", fullScreen = true, scrollContent = true) {
        val index = remember(catalogVersion) { catalogs.directory }
        val catalog = remember(data.catalog) { ServiceCatalog.read(data.catalog) }
        val options = remember(index, catalog) { index.choices(catalog) }
        CardGroup(background = Field) {
            Entry("Поиск по каталогу", "Наборов · " + options.size, R.drawable.ic_search, Sky) {
                launch {
                    val id = sheets.choose("Состав набора", options) ?: return@launch
                    sheets.info("Состав набора", index.describe(id, catalog))
                }
            }
            DividerLine()
            Entry(
                "Сравнить наборы",
                catalogNotice ?: "Посмотреть изменения до применения",
                R.drawable.ic_route_services,
                Sky,
            ) {
                launch { compareRelease(index) }
            }
        }
        Heading("Версии каталога")
        CardGroup(background = Field) {
            Property("Для поиска", "V2Fly · " + index.release.tag)
            if (status.running) {
                DividerLine()
                Property("В сеансе", remember(applied.revision) { ServiceCatalog.versions(applied) })
            }
            DividerLine()
            Property("Сохранено", remember(data.revision) { ServiceCatalog.versions(data) })
            if (catalogs.success > 0) {
                DividerLine()
                Property(
                    "Проверено",
                    DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT)
                        .format(Date(catalogs.success * 1000)),
                )
            }
        }
        Caption("Обновление поиска не меняет правила. Сначала сравните наборы и подтвердите изменения.")
        Heading("Обновления")
        Caption(if (catalogs.busy) "Проверяем выпуск…" else catalogs.result)
        SwitchRow("Проверять раз в сутки", catalogs.auto) { enabled ->
            launch {
                withContext(Dispatchers.IO) { catalogs.configure(auto = enabled) }
                catalogVersion++
            }
        }
        CardGroup(background = Field) {
            Entry("Проверить сейчас", icon = R.drawable.ic_refresh, enabled = !catalogs.busy) {
                launch { refreshCatalog(true) }
            }
            DividerLine()
            Entry("Импорт локального JSON", icon = R.drawable.ic_doc) {
                system(DeviceAction.OpenCatalog)
            }
            if (data.previousCatalog != null) {
                DividerLine()
                Entry(
                    "Откатить назначения…",
                    "Сравнить с прежним составом",
                    R.drawable.ic_router,
                    Amber,
                ) {
                    launch {
                        val combined = catalog.merge(ServiceCatalog.read(data.previousCatalog))
                        reviewRoutes(data.copy(catalog = combined, previousCatalog = null))
                    }
                }
            }
            if (catalogs.canRollback) {
                DividerLine()
                Entry("Откатить выпуск поиска…", icon = R.drawable.ic_refresh, tone = Amber) {
                    launch {
                        if (
                            sheets.confirm(
                                "Вернуть предыдущий выпуск?",
                                "Назначения сохранятся. Этот выпуск больше не будет установлен автоматически.",
                                "Откатить",
                            )
                        ) {
                            withContext(Dispatchers.IO) { catalogs.rollback() }
                            catalogVersion++
                            updateCatalogNotice()
                        }
                    }
                }
            }
        }
    }
}

/**
 * Лимит относится к прочитанным байтам независимо от размера, заявленного поставщиком документа.
 */
internal suspend fun Client.importCatalog(uri: Uri) {
    if (uri.scheme != "content") throw DisplayIssue("Выберите локальный документ JSON.")
    val before = data
    val combined =
        withContext(Dispatchers.IO) {
            val bytes =
                context.contentResolver.openInputStream(uri)?.use { input ->
                    val out = ByteArrayOutputStream()
                    val block = ByteArray(8192)
                    while (true) {
                        val n = input.read(block)
                        if (n < 0) break
                        if (out.size() + n > ServiceCatalog.MAX_BYTES)
                            throw DisplayIssue("Файл каталога превышает 1 МиБ.")
                        out.write(block, 0, n)
                    }
                    out.toByteArray()
                } ?: throw DisplayIssue("Не удалось прочитать каталог.")
            ServiceCatalog.read(before.catalog)
                .importLocal(ServiceCatalog.read(SubscriptionParser.decode(bytes)))
        }
    reviewRoutes(before.copy(catalog = combined, previousCatalog = before.catalog))
}

/**
 * Сравнить закреплённые условия с выпуском поиска. Частичное покрытие требует выбора пользователя.
 */
internal suspend fun Client.compareRelease(index: CatalogDirectory) {
    val before = data
    val update = withContext(Dispatchers.Default) { index.propose(before) }
    if (!update.hasComplete && !update.hasPartial) {
        sheets.info(
            "Нет изменений для применения",
            update.notes.joinToString("\n").ifBlank { "Состав выбранных сервисов не изменился." },
        )
        return
    }
    var partial by mutableStateOf(!update.hasComplete)
    sheets.show(
        "Назначения · " + index.release.tag,
        "Сравнить",
        cancel = true,
        fullScreen = true,
        commit = {
            val next =
                before.copy(catalog = update.build(partial), previousCatalog = before.catalog)
            reviewRoutes(next)
        },
    ) {
        if (update.hasPartial)
            Notice(
                "Условия regexp и keyword не действуют. Учитываются только поддерживаемые адреса.",
                Amber,
            )
        if (update.hasPartial && update.hasComplete)
            SwitchRow("Сравнить также частичные наборы", partial) { partial = it }
        LazyColumn(Modifier.fillMaxWidth().weight(1f), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            item {
                Caption("До подтверждения действуют прежние правила. Если адреса пересекаются, выберите группу для них.")
            }
            items(update.notes) { note ->
                Caption(note, tone = Fore)
                Spacer(Modifier.height(10.dp))
                DividerLine()
            }
            item {
                Action("Отклонить этот выпуск", flat = true, tone = Amber) {
                    launch {
                        withContext(Dispatchers.IO) { catalogs.configure(dismiss = index.release.tag) }
                        updateCatalogNotice()
                        catalogVersion++
                        sheets.dismiss()
                    }
                }
            }
        }
    }
}
