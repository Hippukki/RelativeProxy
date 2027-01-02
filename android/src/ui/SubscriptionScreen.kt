// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import java.text.DateFormat
import java.util.Date
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Показать локальную дату и время по секундам Unix. Пропущенная дата не означает 1970 год. */
private fun subscriptionDate(seconds: Long?): String =
    if (seconds == null || seconds <= 0) "Нет данных"
    else
        DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT)
            .format(Date(seconds * 1000))

/** Сведения поставщика могут включать другие устройства и отличаться от счётчика телефона. */
@Composable
private fun SubscriptionSummary(source: SubscriptionRecord, count: Int) {
    val now = System.currentTimeMillis() / 1000
    val failed = source.lastAttempt > source.lastSuccess
    val expired = source.expired(now)
    CardGroup(background = Field) {
        Property("Серверов в списке", count.toString())
        DividerLine()
        Property("Обновлено", subscriptionDate(source.lastSuccess))
        if (failed) {
            DividerLine()
            Property("Последняя попытка", subscriptionDate(source.lastAttempt), Amber)
        }
        if (source.auto) {
            DividerLine()
            val next = source.lastAttempt + if (failed) 3600L else 86400L
            Property(
                "Проверка на обзоре без VPN",
                if (SubscriptionClient.due(source, now)) "При открытии"
                else "Не раньше ${subscriptionDate(next)}",
            )
        }
    }
    source.result?.let { Notice(it, if (failed || expired) Amber else Sky) }
    Heading("По данным поставщика")
    CardGroup(background = Field) {
        Property("Срок действия", subscriptionDate(source.expires), if (expired) Amber else Fore)
        DividerLine()
        Property("Получено", TrafficDates.format(source.download))
        DividerLine()
        Property("Отправлено", TrafficDates.format(source.upload))
        DividerLine()
        Property("Лимит", TrafficDates.format(source.total))
    }
    Caption("Поставщик может учитывать и другие устройства. В «Трафике» показан только этот телефон.")
}

/** Открыть подписки независимо от результатов поиска серверов. */
internal suspend fun Client.sources() {
    sheets.show("Подписки", secure = true) {
        val counts = remember(data.revision) { data.connections.groupingBy { it.source }.eachCount() }
        if (status.running) Caption("Для добавления и изменения подписок отключите VPN.")
        Action(
            "Добавить подписку",
            Modifier.fillMaxWidth(),
            R.drawable.ic_plus,
            primary = true,
            enabled = !status.running,
        ) {
            launch { subscription() }
        }
        if (data.subscriptions.isEmpty()) Caption("Подписок пока нет")
        else
            CardGroup(background = Field) {
                data.subscriptions.forEachIndexed { index, source ->
                    if (index > 0) DividerLine()
                    Entry(
                        source.name,
                        "Серверов · ${counts[source.id] ?: 0} · " +
                            when {
                                source.expired(System.currentTimeMillis() / 1000) -> "Доступ истёк"
                                source.auto -> "Автообновление"
                                source.url == null -> "Без ссылки"
                                else -> "Вручную"
                            },
                        R.drawable.ic_layers,
                        Sky,
                    ) {
                        launch { sourceInfo(source) }
                    }
                }
            }
    }
}

/** Показать последнюю проверку, расписание и действия с источником. */
internal suspend fun Client.sourceInfo(original: SubscriptionRecord) {
    sheets.show(original.name, "Закрыть", secure = true, fullScreen = true, scrollContent = true) {
        val source = data.subscriptions.find { it.id == original.id } ?: return@show
        val count = remember(data.revision) { data.connections.count { it.source == source.id } }
        SubscriptionSummary(source, count)
        Heading("Управление")
        if (status.running) Caption("Чтобы изменить подписку, отключите VPN.")
        if (source.url != null) {
            SwitchRow("Обновлять раз в сутки", source.auto, enabled = !status.running) { enabled ->
                launch {
                    save(
                        data.copy(
                            subscriptions =
                                data.subscriptions.map {
                                    if (it.id == source.id) it.copy(auto = enabled) else it
                                }
                        )
                    )
                }
            }
        }
        CardGroup(background = Field) {
            Entry("Название и ссылка", icon = R.drawable.ic_settings, enabled = !status.running) {
                launch { subscription(source) }
            }
            if (source.url != null) {
                DividerLine()
                Entry("Обновить список", icon = R.drawable.ic_refresh, tone = Sky, enabled = !status.running) {
                    launch {
                        requireIdle()
                        sheets.show(
                            "Обновление подписки",
                            "Проверить",
                            cancel = true,
                            secure = true,
                            commit = { updateSubscription(source) },
                        ) {
                            Caption(
                                "Проверить доступные серверы «${source.name}» и показать изменения?"
                            )
                        }
                    }
                }
            }
            DividerLine()
            Entry("Удалить подписку", icon = R.drawable.ic_close, tone = Rose, enabled = !status.running) {
                launch {
                    requireIdle()
                    val before = data
                    val ids =
                        before.connections.filter { it.source == source.id }.map { it.id }.toSet()
                    val affected = before.affected(ids)
                    val text =
                        "Будут удалены серверы «${source.name}» (${ids.size})." +
                            if (affected.isEmpty()) ""
                            else "\n\nПриостановятся группы «" + affected.joinToString("», «") { it.name } + "»."
                    if (sheets.confirm("Удалить подписку?", text, "Удалить")) {
                        save(
                            before
                                .applyReplacements(ids.associateWith { null })
                                .copy(
                                    subscriptions =
                                        before.subscriptions.filterNot { it.id == source.id }
                                )
                        )
                        sheets.dismiss()
                    }
                }
            }
        }
    }
}

/** Подготовить подключение по ссылке или изменение существующего источника. */
internal suspend fun Client.subscription(existing: SubscriptionRecord? = null) {
    requireIdle()
    val before = data
    var name by mutableStateOf(existing?.name.orEmpty())
    var address by mutableStateOf(existing?.url.orEmpty())
    var auto by mutableStateOf(existing?.auto ?: false)
    /** Разрешить прежнее имя только у той подписки, которую обновляем. */
    fun title(except: String?): String {
        val value = name.trim()
        if (value.isBlank() || !isSafeText(value)) throw DisplayIssue("Укажите название подписки.")
        if (before.subscriptions.any { it.id != except && it.name.equals(value, true) })
            throw DisplayIssue("Выберите другое название, чтобы различать поставщиков.")
        return value
    }
    sheets.show(
        if (existing == null) "Добавить подписку" else "Управление подпиской",
        "Проверить",
        cancel = true,
        secure = true,
        fullScreen = true,
        scrollContent = true,
        commit = {
            requireIdle()
            if (before.revision != data.revision)
                throw DisplayIssue("Настройки изменились. Откройте форму заново.")
            val url = SubscriptionClient.address(address).toASCIIString()
            val duplicate = SubscriptionChange.find(before, url)
            if (duplicate != null && existing != null && existing.id != duplicate.id)
                throw DisplayIssue("Эта ссылка уже добавлена в «${duplicate.name}».")
            val label = title((existing ?: duplicate)?.id)
            val source =
                existing?.copy(
                    name = label,
                    url = url,
                    auto = auto,
                    sendDeviceId = existing.sendDeviceId && existing.url == url,
                ) ?: duplicate ?: SubscriptionRecord(label, url, auto = auto)
            if (
                existing == null &&
                    duplicate != null &&
                    !sheets.confirm(
                        "Подписка уже добавлена",
                        "Обновить «${duplicate.name}» с сохранением назначений и избранного?",
                        "Обновить",
                    )
            )
                false
            else updateSubscription(source)
        },
    ) {
        Input("Название", name, "Например, Европа", limit = 80) { name = it }
        Input("Ссылка поставщика · HTTPS", address, "Вставьте ссылку", secret = true) {
            address = it
        }
        SwitchRow("Обновлять автоматически раз в сутки", auto) { auto = it }
        Notice(
            "Проверка покажет состав и причины пропусков. Правила, DNS и лимиты останутся вашими."
        )
        if (existing != null) {
            Action("Сохранить без обновления", Modifier.fillMaxWidth(), R.drawable.ic_check) {
                launch {
                    if (address != existing.url.orEmpty())
                        throw DisplayIssue("Сначала проверьте новую ссылку.")
                    if (auto && existing.url == null)
                        throw DisplayIssue("Для обновления требуется ссылка.")
                    val label = title(existing.id)
                    save(
                        before.copy(
                            subscriptions =
                                before.subscriptions.map {
                                    if (it.id == existing.id)
                                        existing.copy(name = label, auto = auto)
                                    else it
                                }
                        )
                    )
                    sheets.dismiss()
                }
            }
        }
    }
    address = ""
}

/**
 * До явного согласия ID не запрашиваем. Поздний ответ не заменяет изменённые пользователем
 * настройки.
 */
internal suspend fun Client.updateSubscription(
    original: SubscriptionRecord,
    automatic: Boolean = false,
): Boolean {
    val before = data
    val now = System.currentTimeMillis() / 1000
    var source = original
    /** Автообновление не должно прерывать работу на другом экране. */
    fun current() =
        before.revision == data.revision &&
            !Tunnel.state.running &&
            (!automatic || sheets.current == null && page == Section.Home)
    /** Ответ по изменённой ссылке не обновляет сведения прежней подписки. */
    fun sameSource() = before.subscriptions.any { it.id == source.id && it.url == source.url }
    if (source.url == null || !current()) return false
    while (true) {
        val result =
            try {
                withContext(Dispatchers.IO) {
                    val preview =
                        SubscriptionClient.check(source) { Vault.subscriptionKey(context) }
                    preview to SubscriptionChange.prepare(before, source, preview, now)
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: Exception) {
                if (!current()) return false
                val message =
                    (error as? DisplayIssue)?.message
                        ?: "Не удалось прочитать список. Проверьте формат и количество записей."
                if (sameSource()) save(SubscriptionChange.failure(before, source.id, message, now))
                journal.warning("SubscriptionFailed")
                if (!automatic) sheets.info("Подписка не обновлена", message)
                return sameSource()
            }
        if (!current()) {
            if (!automatic) throw DisplayIssue("Настройки изменились. Повторите проверку.")
            return false
        }
        val (preview, change) = result
        if (preview.requiresDeviceId && !automatic && !source.sendDeviceId) {
            if (
                !sheets.confirm(
                    "Привязать устройство?",
                    "Провайдер запрашивает ID устройства (HWID). При проверке и обновлениях он получит постоянный ID этой установки и название ОС. " +
                        "Проверка может занять место в подписке ещё до сохранения списка.",
                    "Привязать",
                ) || !current()
            )
                return false
            source = source.copy(sendDeviceId = true)
            continue
        }
        if (change.error != null) {
            if (sameSource()) save(change.next)
            journal.warning("SubscriptionFailed")
            if (!automatic) reviewSubscription(change, preview, now)
            return sameSource()
        }
        if (automatic) {
            if (!sameSource()) return false
            save(change.next)
        } else if (!reviewSubscription(change, preview, now)) return false
        checks.clear()
        journal.info("SubscriptionUpdated")
        if (!automatic) go(Section.Profiles)
        return true
    }
}

/** Подписка меняет список серверов только после подтверждения совместимого ответа. */
@Composable
private fun SubscriptionChanges(preview: SubscriptionPreview, change: SubscriptionChange) {
    val available = remember(preview) { preview.available }
    val damaged = remember(preview) { preview.items.any { it.damaged } }
    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
        change.error?.let { Notice("$it\nПоследний рабочий список не заменён.", Amber) }
        CardGroup(background = Field) {
            Property(
                "Совместимо",
                "$available из ${preview.items.size}",
                if (available == preview.items.size && available > 0) Mint else Amber,
            )
            if (change.error == null) {
                DividerLine()
                Property("Новых серверов", change.added.toString())
                DividerLine()
                Property("Будет удалено", change.removed.size.toString())
            }
            preview.expires?.let {
                DividerLine()
                Property("Срок действия", subscriptionDate(it))
            }
        }
        Caption("Проверен формат. Доступность серверов проверяется отдельно.")
        if (damaged && change.error == null)
            Notice("Ответ неполный. Прежние серверы сохранятся.", Amber)
        if (change.affected.isNotEmpty())
            Notice("Проверьте замену в группах «" + change.affected.joinToString("», «") + "».", Amber)
    }
}

/** Один прокручиваемый список для замен и всех принятых или пропущенных строк ответа. */
internal suspend fun Client.reviewSubscription(
    change: SubscriptionChange,
    preview: SubscriptionPreview,
    now: Long,
): Boolean {
    val draft = change.next
    val replacements = mutableStateMapOf<String, String>()
    val alternatives =
        if (change.unresolved.isEmpty()) emptyList()
        else listOf("" to "Без замены") + draft.eligible(now).map { it.id to draft.display(it) }
    val labels = alternatives.toMap()
    val allowed = change.error == null
    return sheets.show(
        "Состав подписки",
        if (allowed) "Применить" else "Закрыть",
        cancel = allowed,
        secure = true,
        fullScreen = true,
        commit = {
            if (allowed) save(change.resolve(replacements.toMap()))
            true
        },
    ) {
        LazyColumn(
            Modifier.fillMaxSize(),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            item { SubscriptionChanges(preview, change) }
            if (change.unresolved.isNotEmpty()) {
                item {
                    Notice(
                        "Замена затронет все связанные группы и может изменить расход платного пакета. Без замены останутся только ранее разрешённые серверы.",
                        Amber,
                    )
                }
                items(change.unresolved, key = { it.id }) { server ->
                    val selected = replacements[server.id].orEmpty()
                    Picker(server.name, labels.getValue(selected)) {
                        launch {
                            val key = sheets.choose(server.name, alternatives, selected) ?: return@launch
                            if (key.isEmpty()) replacements.remove(server.id)
                            else replacements[server.id] = key
                        }
                    }
                }
            }
            items(preview.items) { item ->
                Row(
                    Modifier.fillMaxWidth().padding(vertical = 6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    CountryFlag(item.country)
                    Column(Modifier.weight(1f)) {
                        Title(item.name, size = 14)
                        Caption(
                            listOfNotNull(
                                    countryName(item.country),
                                    item.reason ?: item.server?.description,
                                )
                                .joinToString(" · "),
                            tone = if (item.server == null) Amber else Soft,
                        )
                    }
                    if (item.server == null) Caption("Пропущено", tone = Amber, size = 11)
                    else Symbol(R.drawable.ic_check)
                }
                DividerLine()
            }
        }
    } && allowed
}
