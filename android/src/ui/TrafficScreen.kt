// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.text.InputType
import android.widget.CheckBox
import android.widget.LinearLayout
import java.time.LocalDate

/** Отобразить собственный расход пакета с учётом даты начала периода и доступности истории. */
internal fun TrafficSeed.summary(limit: TrafficLimit): String {
    if (unavailable)
        return "История недоступна · " +
            if (limit.stop) "подключение приостановлено" else "расход неизвестен"
    val amount = TrafficDates.format(used) + " из " + TrafficDates.format(limit.bytes)
    return amount +
        when {
            used >= limit.bytes && limit.stop -> " · Остановлено"
            used >= limit.bytes -> " · Лимит исчерпан"
            else -> " · Осталось " + TrafficDates.format(limit.bytes - used)
        }
}

/** Получить сводку без реквизитов и без сложения промежуточных итогов. */
internal fun Main.renderTraffic(body: LinearLayout) =
    with(body) {
        val archive = Vault.traffic(this@renderTraffic)
        val today = LocalDate.now()
        val budgets = data.limits.filter { lim -> data.connections.any { it.id == lim.profile } }
        val ranges = mutableListOf("Сегодня", "Последние 7 дней")
        if (budgets.isEmpty()) ranges += "Текущий месяц"
        else
            ranges +=
                budgets.map { l ->
                    "Период · " + data.connections.first { it.id == l.profile }.name
                }
        trafficRange = trafficRange.coerceIn(0, ranges.lastIndex)
        val from =
            when (trafficRange) {
                0 -> today
                1 -> today.minusDays(6)
                else ->
                    TrafficDates.period(
                        today,
                        if (budgets.isEmpty()) 1 else budgets[trafficRange - 2].day,
                    )
            }
        item(ranges[trafficRange], "С " + from + " по " + today) {
            menu(
                "Выберите период",
                ranges.mapIndexed { i, label ->
                    label to
                        {
                            trafficRange = i
                            navigate(TRAFFIC_PAGE)
                        }
                },
            )
        }
        val days = runCatching { archive.range(from, today) }.getOrNull()
        if (days == null) note("Не удалось прочитать историю. Проверьте доступ к хранилищу.")
        else {
            val rows = days.flatMap { it.rows.values }
            val sections = listOf("proxy" to "Прокси", "vpn" to "VPN", "direct" to "Напрямую")
            for ((key, name) in sections) {
                val part = rows.filter { it.key.direction == key }
                val amount = if (part.isEmpty()) null else part.sumOf { it.total }
                item(name, TrafficDates.format(amount), trafficDirection == key) {
                    trafficDirection = key
                    trafficProfile = null
                    navigate(TRAFFIC_PAGE)
                }
            }
            val candidates =
                rows
                    .filter { it.key.direction == trafficDirection }
                    .map { it.key.profile }
                    .distinct()
            if (trafficProfile !in candidates || candidates.size < 2) trafficProfile = null
            fun profileLabel(id: String) =
                data.connections.find { it.id == id }?.name ?: "Прежний профиль · " + id.take(6)
            if (candidates.size > 1)
                item("Подключение", trafficProfile?.let(::profileLabel) ?: "Все подключения") {
                    menu(
                        "Подключение",
                        listOf(
                            "Все подключения" to
                                {
                                    trafficProfile = null
                                    navigate(TRAFFIC_PAGE)
                                }
                        ) +
                            candidates.map { id ->
                                profileLabel(id) to
                                    {
                                        trafficProfile = id
                                        navigate(TRAFFIC_PAGE)
                                    }
                            },
                    )
                }
            fun match(r: TrafficRow) =
                r.key.direction == trafficDirection &&
                    (trafficProfile == null || r.key.profile == trafficProfile)
            val chart =
                days.map { d ->
                    val items = d.rows.values.filter(::match)
                    d.day to if (items.isEmpty()) null else items.sumOf { it.total }
                }
            val accent =
                when (trafficDirection) {
                    "vpn" -> 0xff80b8ff.toInt()
                    "proxy" -> 0xffffc178.toInt()
                    else -> Mint
                }
            add(TrafficChart(this@renderTraffic, chart, accent), h = dp(154), top = 13)
            val selected = rows.filter(::match)
            if (selected.isEmpty()) note("Нет данных за выбранный период.")
            else {
                note(
                    "↓ Получено " +
                        TrafficDates.format(selected.sumOf { it.down }) +
                        "    ↑ Отправлено " +
                        TrafficDates.format(selected.sumOf { it.up })
                )
                fun details(name: String, key: (TrafficKey) -> String?) {
                    section(name)
                    if (selected.none { key(it.key) != null }) {
                        note("Нет данных для разбивки.")
                        return
                    }
                    val totals =
                        selected
                            .groupBy { key(it.key) ?: "Без разбивки" }
                            .toList()
                            .sortedByDescending { it.second.sumOf { r -> r.total } }
                    for ((label, items) in totals) note(
                        label +
                            " · " +
                            TrafficDates.format(items.sumOf { it.total }) +
                            "   ↓ " +
                            TrafficDates.format(items.sumOf { it.down }) +
                            "   ↑ " +
                            TrafficDates.format(items.sumOf { it.up })
                    )
                }
                details("По группам") { it.label }
                details("По сервисам") { it.service }
                details("По приложениям") { it.app?.let { pkg -> installed[pkg] ?: pkg } }
            }
        }
        section("Лимиты подключений")
        val seeds = archive.seed(budgets, today).associateBy { it.profile }
        val proxies = data.connections.filter { it.server.isProxy }
        if (proxies.isEmpty()) note("Добавьте HTTP/HTTPS-профиль для настройки пакета.")
        for (c in proxies) {
            val limit = budgets.find { it.profile == c.id }
            item(
                c.name,
                if (limit == null) "Задать лимит" else seeds.getValue(c.id).summary(limit),
            ) {
                editLimit(c, limit)
            }
        }
        for (source in data.subscriptions) item(source.name, "Данные поставщика") {
            info(source.name, source.summary())
        }
        note(
            "Это оценка на данном устройстве. Строки разных разбивок описывают один и тот же объём. Служебные запросы учитываются при наличии данных. Трафик приложений вне VPN не учтён. Счётчик провайдера может отличаться."
        )
        add(button("Обновить") { navigate(TRAFFIC_PAGE) }, top = 12)
    }

/** Объяснить последствия редактирования ограничений всех зависимых групп. */
private fun Main.editLimit(c: ConnectionRecord, current: TrafficLimit?) {
    val fields = column()
    val number =
        fields.field(
            "Размер пакета в ГБ",
            "10",
            (current?.bytes ?: 10_000_000_000L)
                .toBigDecimal()
                .movePointLeft(9)
                .stripTrailingZeros()
                .toPlainString(),
            18,
            InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_DECIMAL,
        )
    val start =
        fields.field(
            "День начала периода",
            "1–31",
            (current?.day ?: 1).toString(),
            2,
            InputType.TYPE_CLASS_NUMBER,
        )
    val warning =
        fields.field(
            "Предупредить при расходе, %",
            "80",
            (current?.warn ?: 80).toString(),
            3,
            InputType.TYPE_CLASS_NUMBER,
        )
    val stop =
        fields.add(
            CheckBox(this).apply {
                text = "Останавливать передачи при 100%"
                isChecked = current?.stop ?: true
                setTextColor(Text)
            },
            top = 7,
        )
    val remove =
        if (current == null) null
        else
            fields.add(
                CheckBox(this).apply {
                    text = "Снять лимит без удаления истории"
                    setTextColor(Text)
                },
                top = 7,
            )
    val affected = data.affected(setOf(c.id))
    if (affected.isNotEmpty())
        fields.note("Затронуты группы · " + affected.joinToString { it.name })
    fields.note(
        "1 ГБ = 1 000 000 000 байт. Из-за уже передаваемых данных и задержки измерений расход может немного превысить порог."
    )
    form("Лимит · " + c.name, fields, "Проверить") {
        var next = data.copy(limits = data.limits.filterNot { it.profile == c.id })
        val effect =
            if (remove?.isChecked == true) "Лимит будет снят. История сохранится."
            else {
                val limit =
                    try {
                        val raw = number.text.toString().trim().replace(',', '.')
                        require(raw.matches(Regex("[0-9]+([.][0-9]{1,9})?")))
                        TrafficLimit(
                            c.id,
                            raw.toBigDecimal().movePointRight(9).longValueExact(),
                            start.text.toString().toInt(),
                            warning.text.toString().toInt(),
                            stop.isChecked,
                        )
                    } catch (_: Exception) {
                        throw DisplayIssue(
                            "Проверьте размер пакета, день от 1 до 31 и порог от 1 до 100%."
                        )
                    }
                next = next.copy(limits = next.limits + limit)
                val seed = Vault.traffic(this).seed(listOf(limit), LocalDate.now()).single()
                seed.summary(limit) +
                    if (limit.stop) ". При исчерпании остановятся все передачи этого профиля."
                    else ". Только предупреждение. Прокси продолжит работу."
            }
        confirm(
            "Применить лимит?",
            effect +
                if (Tunnel.state.running) "\nИзменение вступит в силу после переподключения."
                else "",
            "Сохранить",
        ) {
            save(next, true)
        }
    }
}
