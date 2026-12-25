// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.text.InputType
import android.widget.CheckBox
import java.text.DateFormat
import java.util.Date
import java.util.Locale
import kotlin.concurrent.thread

/** Показать период и объёмы поставщика с явными пропусками. */
internal fun SubscriptionRecord.summary(): String {
    fun date(t: Long?) =
        if (t == null || t <= 0) "Нет данных"
        else
            DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT)
                .format(Date(t * 1000))
    fun bytes(n: Long?) =
        n?.let { String.format(Locale("ru"), "%.3f ГБ", it / 1e9) } ?: "Нет данных"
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
    fields.note(
        "Проверка покажет состав и причины пропусков. Назначения, DNS и лимиты остаются под вашим контролем."
    )
    if (existing != null) {
        fields.note(existing.summary())
    }
    form(
        if (existing == null) "Добавить подписку" else "Управление подпиской",
        fields,
        "Проверить",
    ) {
        val title = name.text.toString().trim()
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
            existing?.copy(name = title, url = url, auto = auto.isChecked)
                ?: duplicate
                ?: SubscriptionRecord(title, url, auto = auto.isChecked)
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
}

/** Проверить состав без записи до согласия либо обновить по явно разрешённому расписанию. */
internal fun Main.checkSubscription(source: SubscriptionRecord, automatic: Boolean = false) {
    val previous = data
    val url = source.url ?: return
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
        val result = runCatching { SubscriptionClient.check(url) }
        val preview = result.getOrNull()
        val change =
            preview?.let {
                runCatching { SubscriptionChange.prepare(previous, source, it, now) }.getOrNull()
            }
        runOnUiThread {
            if (automatic) refreshing = false
            if (isDestroyed || isFinishing || dialog?.isShowing == false) return@runOnUiThread
            dialog?.dismiss()
            if (
                previous.revision != data.revision ||
                    Tunnel.state.running ||
                    automatic && !hasWindowFocus()
            ) {
                if (!automatic) say("Настройки изменились. Повторите проверку.")
                return@runOnUiThread
            }
            if (preview == null || change == null) {
                val message =
                    (result.exceptionOrNull() as? DisplayIssue)?.message
                        ?: "Не удалось прочитать список. Проверьте формат и количество записей."
                if (data.subscriptions.any { it.id == source.id && it.url == source.url })
                    save(SubscriptionChange.failure(previous, source.id, message, now))
                journal.warning("SubscriptionFailed")
                if (!automatic) info("Подписка не обновлена", message)
                return@runOnUiThread
            }
            if (automatic || change.error != null) {
                if (data.subscriptions.any { it.id == source.id && it.url == source.url })
                    save(change.next)
                if (change.error != null) journal.warning("SubscriptionFailed")
                else journal.info("SubscriptionUpdated")
                if (automatic) return@runOnUiThread
            }
            val lines =
                preview.items.mapIndexed { i, item ->
                    "${i+1}. ${item.name} · ${item.country?.let{Status(countryCode=it).country}?:"Страна неизвестна"}\n" +
                        (item.reason ?: "✓ " + item.server?.description)
                }
            val message = buildString {
                append(
                    "Совместимы ${preview.available} из ${preview.items.size} · Новых ${change.added} · Удалено ${change.removed.size}\n"
                )
                append("Проверен формат. Доступность проверяется отдельно.\n")
                if (change.error != null) append("\n${change.error}\n")
                if (preview.items.any { it.damaged })
                    append("\nОтвет неполный. Прежние серверы сохранятся.\n")
                if (change.affected.isNotEmpty())
                    append(
                        "\nПроверьте замену в группах «" +
                            change.affected.joinToString("», «") +
                            "».\n"
                    )
                if (preview.expires != null)
                    append(
                        "\nСрок действия · " +
                            DateFormat.getDateTimeInstance()
                                .format(Date(requireNotNull(preview.expires) * 1000)) +
                            "\n"
                    )
                append("\n" + lines.joinToString("\n\n"))
            }
            if (change.error != null) info("Состав подписки", message)
            else reviewSubscription(change, message, now)
        }
    }
}

/** Согласовать замену отозванных серверов, не меняя другие назначения источника. */
private fun Main.reviewSubscription(change: SubscriptionChange, message: String, now: Long) {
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
            "Выбор затронет все связанные группы и может изменить расход платного пакета. Без замены останутся только ранее разрешённые серверы. Если их нет, передача остановится."
        )
        chooseMapping(
            body,
            "Сопоставить подключения",
            change.unresolved.associate { it.id to it.name },
            choices,
            replacements,
        )
    }
    body.note(message)
    form("Состав подписки", body, "Применить") {
        val next = change.resolve(replacements)
        if (save(next)) {
            connectionChecks.clear()
            journal.info("SubscriptionUpdated")
            navigate(PROFILES_PAGE)
        }
    }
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
