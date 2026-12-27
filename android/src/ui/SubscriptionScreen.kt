// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.text.InputType
import android.widget.CheckBox
import android.widget.LinearLayout
import java.text.DateFormat
import java.util.Date
import kotlin.concurrent.thread

/** Показать период и объёмы поставщика с явными пропусками. */
internal fun SubscriptionRecord.summary(): String {
    /** Форматировать время поставщика с явной отметкой об отсутствии данных. */
    fun date(seconds: Long?) =
        if (seconds == null || seconds <= 0) "Нет данных"
        else
            DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT)
                .format(Date(seconds * 1000))
    /** Показать объём в единицах устройства. */
    fun bytes(value: Long?) = TrafficDates.format(value)
    return "Провайдер · сведения на " +
        date(lastSuccess) +
        "\nСрок действия · " +
        date(expires) +
        "\nПолучено · " +
        bytes(download) +
        "     Отправлено · " +
        bytes(upload) +
        "\nЛимит · " +
        bytes(total) +
        "\nПоследняя попытка · " +
        date(lastAttempt) +
        "\n" +
        (result ?: "Нет данных")
}

/** Добавить или обновить подписку без показа адреса. */
internal fun Main.subscription(existing: SubscriptionRecord? = null) {
    if (!editable()) return
    val fields = column()
    val name = fields.field("Название", "Например, Европа", existing?.name.orEmpty(), 80)
    val address =
        fields.field(
            "Ссылка поставщика · HTTPS",
            "Вставьте ссылку",
            existing?.url.orEmpty(),
            8192,
            InputType.TYPE_CLASS_TEXT or
                InputType.TYPE_TEXT_VARIATION_PASSWORD or
                InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS,
        )
    val auto =
        fields.add(
            CheckBox(this).apply {
                text = "Обновлять раз в сутки"
                setTextColor(Text)
                isChecked = existing?.auto == true
            },
            top = 10,
        )
    fields.notice(
        "Проверка покажет состав и причины пропусков. Правила, DNS и лимиты останутся вашими."
    )
    if (existing != null) {
        fields.note(existing.summary())
    }
    form(
        if (existing == null) "Добавить подписку" else "Управление подпиской",
        fields,
        "Проверить",
    ) {
        submitSubscription(existing, name.text.toString().trim(), address, auto.isChecked)
    }
}

/** Проверить дубликаты до сетевого запроса и сразу очистить поле принятой ссылки. */
private fun Main.submitSubscription(
    existing: SubscriptionRecord?,
    title: String,
    address: android.widget.EditText,
    automatic: Boolean,
) {
    if (title.isBlank() || !isSafeText(title)) throw DisplayIssue("Укажите название подписки.")
    val url = SubscriptionClient.address(address.text.toString()).toASCIIString()
    val duplicate = SubscriptionChange.find(data, url)
    if (duplicate != null && existing != null && existing.id != duplicate.id)
        throw DisplayIssue("Ссылка уже добавлена в «${duplicate.name}».")
    if (
        data.subscriptions.any {
            it.id != (existing ?: duplicate)?.id && it.name.equals(title, true)
        }
    )
        throw DisplayIssue("Выберите другое название, чтобы различать поставщиков.")
    val source =
        existing?.copy(
            name = title,
            url = url,
            auto = automatic,
            sendDeviceId = existing.sendDeviceId && existing.url == url,
        ) ?: duplicate ?: SubscriptionRecord(title, url, auto = automatic)
    address.text.clear()
    if (duplicate != null && existing == null)
        confirm(
            "Подписка уже добавлена",
            "Обновить «${duplicate.name}» с сохранением назначений и избранного?",
            "Обновить",
        ) {
            checkSubscription(source)
        }
    else checkSubscription(source)
}

/** Проверить состав без записи до согласия либо обновить по явно разрешённому расписанию. */
internal fun Main.checkSubscription(source: SubscriptionRecord, automatic: Boolean = false) {
    val previous = data
    if (source.url == null) return
    val dialog =
        if (automatic) null
        else
            secureDialog(
                AlertDialog.Builder(this)
                    .setTitle("Проверка подписки")
                    .setMessage("Получаем список серверов…")
                    .setNegativeButton("Отмена", null)
            )
    val now = System.currentTimeMillis() / 1000
    thread(name = "subscription") {
        val result = runCatching {
            val preview =
                SubscriptionClient.check(source) { Vault.subscriptionKey(applicationContext) }
            val change = SubscriptionChange.prepare(previous, source, preview, now)
            preview to change
        }
        runOnUiThread {
            if (automatic) refreshing = false
            if (isDestroyed || isFinishing || dialog?.isShowing == false) return@runOnUiThread
            dialog?.dismiss()
            if (!canApplySubscription(previous, automatic)) return@runOnUiThread

            val (preview, change) =
                result.getOrElse { error ->
                    subscriptionFailed(source, error, now, automatic)
                    return@runOnUiThread
                }
            if (preview.requiresDeviceId && !automatic) {
                confirm(
                    "Привязать устройство?",
                    "Провайдер запрашивает ID устройства (HWID). При проверке и обновлениях он получит " +
                        "постоянный ID этой установки и название ОС. Проверка может занять место в подписке " +
                        "ещё до сохранения списка.",
                    "Привязать",
                ) {
                    if (canApplySubscription(previous, automatic = false))
                        checkSubscription(source.copy(sendDeviceId = true))
                }
            } else showSubscriptionResult(source, preview, change, now, automatic)
        }
    }
}

/** Отбросить поздний ответ после изменения настроек, запуска VPN или ухода в фон. */
private fun Main.canApplySubscription(previous: ClientSettings, automatic: Boolean): Boolean {
    if (automatic && !hasWindowFocus()) return false
    if (previous.revision == data.revision && !Tunnel.state.running) return true
    if (!automatic) say("Настройки изменились. Повторите проверку.")
    return false
}

/** Не переносить результат пробной ссылки на прежнюю подписку того же поставщика. */
private fun Main.sameSource(source: SubscriptionRecord) =
    data.subscriptions.any { it.id == source.id && it.url == source.url }

/** Сохранить только статус запроса к действующей подписке, не заменяя рабочие серверы. */
private fun Main.subscriptionFailed(
    source: SubscriptionRecord,
    error: Throwable,
    now: Long,
    automatic: Boolean,
) {
    val message =
        (error as? DisplayIssue)?.message
            ?: "Не удалось прочитать список. Проверьте формат и количество записей."
    if (sameSource(source)) save(SubscriptionChange.failure(data, source.id, message, now))
    journal.warning("SubscriptionFailed")
    if (!automatic) info("Подписка не обновлена", message)
}

/** Обновить по расписанию или открыть ручное согласование до изменения списка. */
private fun Main.showSubscriptionResult(
    source: SubscriptionRecord,
    preview: SubscriptionPreview,
    change: SubscriptionChange,
    now: Long,
    automatic: Boolean,
) {
    if (change.error != null) {
        if (sameSource(source)) save(change.next)
        journal.warning("SubscriptionFailed")
        if (!automatic) info("Состав подписки", preview.details(change))
        return
    }
    if (!automatic) {
        reviewSubscription(change, preview, now)
        return
    }
    if (sameSource(source) && save(change.next)) {
        connectionChecks.clear()
        journal.info("SubscriptionUpdated")
    }
}

/** Показать изменения, пропуски и срок действия без ссылок и данных авторизации. */
private fun SubscriptionPreview.details(change: SubscriptionChange, full: Boolean = true): String =
    buildString {
        appendLine(
            "Совместимы $available из ${items.size} · Новых ${change.added} · Удалено ${change.removed.size}"
        )
        appendLine("Проверен формат. Доступность проверяется отдельно.")
        if (change.error != null) appendLine("\n${change.error}")
        if (items.any { it.damaged }) appendLine("\nОтвет неполный. Прежние серверы сохранятся.")
        if (change.affected.isNotEmpty())
            appendLine(
                "\nПроверьте замену в группах «" + change.affected.joinToString("», «") + "»."
            )
        expires?.let { seconds ->
            val date = DateFormat.getDateTimeInstance().format(Date(seconds * 1000))
            appendLine("\nСрок действия · $date")
        }
        if (!full) return@buildString
        items.forEachIndexed { index, item ->
            val country =
                item.country?.let { Status(countryCode = it).country } ?: "Страна неизвестна"
            appendLine()
            appendLine("${index + 1}. ${item.name} · $country")
            append(item.reason ?: "✓ " + item.server?.description)
            if (index < items.lastIndex) appendLine()
        }
    }

/** Согласовать замену отозванных серверов, не меняя другие назначения источника. */
internal fun Main.reviewSubscription(
    change: SubscriptionChange,
    preview: SubscriptionPreview,
    now: Long,
) {
    val draft = change.next
    val body = column()
    val replacements = mutableMapOf<String, String>()
    if (change.unresolved.isNotEmpty()) {
        val expired = draft.subscriptions.filter { it.expired(now) }.map { it.id }.toSet()
        val choices =
            listOf("" to "Без замены") +
                draft.connections
                    .filterNot { it.source in expired }
                    .map { it.id to draft.display(it) }
        body.section("Серверы без однозначной замены")
        body.note(
            "Выбор затронет все связанные группы и может изменить расход платного пакета. " +
                "Без замены останутся только ранее разрешённые серверы. Если их нет, передача остановится."
        )
        chooseMapping(
            body,
            "Сопоставить подключения",
            change.unresolved.associate { it.id to it.name },
            choices,
            replacements,
        )
    }
    body.notice(
        preview.details(change, full = false).trim(),
        if (preview.available == preview.items.size) Mint else Amber,
    )
    previewRows(body, preview)
    form("Состав подписки", body, "Применить") {
        val next = change.resolve(replacements)
        if (save(next)) {
            connectionChecks.clear()
            journal.info("SubscriptionUpdated")
            navigate(PROFILES_PAGE)
        }
    }
}

/** Показать страны и причины пропусков с ограниченным числом одновременно созданных элементов. */
private fun Main.previewRows(body: LinearLayout, preview: SubscriptionPreview) {
    val size = 8
    val entries = body.card()
    val pages = body.add(row(), top = 4)

    /** Сменить страницу без изменения черновика замены серверов. */
    fun render(first: Int) {
        entries.removeAllViews()
        pages.removeAllViews()
        val limit = minOf(first + size, preview.items.size)
        for (index in first until limit) {
            val server = preview.items[index]
            val allowed = server.server != null
            val row = entries.listRow()
            val country = server.country?.let { Status(countryCode = it).countryWithFlag }
            val details =
                listOfNotNull(
                    server.name.takeUnless { country == null },
                    server.reason ?: server.server?.description,
                )
            val labels = row.add(column(), 0, weight = 1f)
            labels.add(label(country ?: server.name, 14, Text, true))
            labels.add(
                label(details.joinToString(" · "), 13, if (allowed) Soft else Amber),
                top = 4,
            )
            val icon = if (allowed) R.drawable.ic_check else R.drawable.ic_warn
            row.add(symbol(icon, if (allowed) Mint else Amber), dp(20), dp(20), left = 8)
        }
        if (first > 0) pages.add(link("Назад") { render(first - size) }, 0, weight = 1f)
        if (preview.items.size > size)
            pages.add(label("${first+1}–$limit из ${preview.items.size}", 12), Auto)
        if (limit < preview.items.size) pages.add(link("Далее") { render(limit) }, 0, weight = 1f)
    }
    render(0)
}

/** Удалить источник после указания всех затронутых назначений. */
internal fun Main.removeSource(source: SubscriptionRecord) {
    val ids = data.connections.filter { it.source == source.id }.map { it.id }.toSet()
    val affected = data.affected(ids)
    val text =
        "Будут удалены серверы «${source.name}» (${ids.size})." +
            if (affected.isEmpty()) ""
            else " Будут приостановлены группы «" + affected.joinToString("», «") + "»."
    confirm("Удалить подписку?", text, "Удалить") {
        try {
            val next =
                data
                    .applyReplacements(ids.associateWith { null })
                    .copy(subscriptions = data.subscriptions.filterNot { it.id == source.id })
            if (save(next)) navigate(PROFILES_PAGE)
        } catch (error: DisplayIssue) {
            say(error.message.orEmpty())
        }
    }
}
