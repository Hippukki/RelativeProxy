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
internal fun Main.renderTraffic(body: LinearLayout) {
    val archive = Vault.traffic(this)
    val today = LocalDate.now()
    val names = data.connections.associate { it.id to it.name }
    val budgets = data.limits.filter { it.profile in names }
    val from = selectTrafficPeriod(body, today, budgets, names)
    val days = runCatching { archive.range(from, today) }.getOrNull()
    if (days == null) body.note("Не удалось прочитать историю. Проверьте доступ к хранилищу.")
    else showTraffic(body, days, names)

    showBudgets(body, budgets, archive.seed(budgets, today))
    for (source in data.subscriptions) body.item(source.name, "Данные поставщика") {
        info(source.name, source.summary())
    }
    body.note(
        "Это оценка на данном устройстве. Строки разных разбивок описывают один и тот же объём. " +
            "Служебные запросы учитываются при наличии данных. Трафик приложений вне VPN не учтён. " +
            "Счётчик провайдера может отличаться."
    )
    body.add(button("Обновить") { navigate(TRAFFIC_PAGE) }, top = 12)
}

/** Выбрать календарный или расчётный период и вернуть первую дату графика. */
private fun Main.selectTrafficPeriod(
    body: LinearLayout,
    today: LocalDate,
    budgets: List<TrafficLimit>,
    names: Map<String, String>,
): LocalDate {
    val ranges = mutableListOf("Сегодня", "Последние 7 дней")
    if (budgets.isEmpty()) ranges += "Текущий месяц"
    else ranges += budgets.map { "Период · " + names.getValue(it.profile) }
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
    body.item(ranges[trafficRange], "С $from по $today") {
        val choices =
            ranges.mapIndexed { index, label ->
                label to
                    {
                        trafficRange = index
                        navigate(TRAFFIC_PAGE)
                    }
            }
        menu("Выберите период", choices)
    }
    return from
}

/** Показать суммы направлений за один период до применения фильтра профиля. */
private fun Main.showTraffic(
    body: LinearLayout,
    days: List<TrafficDay>,
    names: Map<String, String>,
) {
    val directions = days.flatMap { it.rows.values }.groupBy { it.key.direction }
    val sections = listOf("proxy" to "Прокси", "vpn" to "VPN", "direct" to "Напрямую")
    for ((key, name) in sections) {
        val amount = directions[key]?.sumOf { it.total }
        body.item(name, TrafficDates.format(amount), trafficDirection == key) {
            trafficDirection = key
            trafficProfile = null
            navigate(TRAFFIC_PAGE)
        }
    }

    val rows = directions[trafficDirection].orEmpty()
    selectTrafficProfile(body, rows.map { it.key.profile }.distinct(), names)
    showTrafficChart(body, days)
    val selected = rows.filter { trafficProfile == null || it.key.profile == trafficProfile }
    if (selected.isEmpty()) {
        body.note("Нет данных за выбранный период.")
        return
    }

    val received = TrafficDates.format(selected.sumOf { it.down })
    val sent = TrafficDates.format(selected.sumOf { it.up })
    body.note("↓ Получено $received    ↑ Отправлено $sent")
    body.trafficDetails("По группам", selected) { it.label }
    body.trafficDetails("По сервисам", selected) { it.service }
    body.trafficDetails("По приложениям", selected) { it.app?.let { pkg -> installed[pkg] ?: pkg } }
}

/** Сбросить фильтр при смене периода, если прежний профиль в нём отсутствует. */
private fun Main.selectTrafficProfile(
    body: LinearLayout,
    candidates: List<String>,
    names: Map<String, String>,
) {
    if (trafficProfile !in candidates || candidates.size < 2) trafficProfile = null
    if (candidates.size < 2) return
    /** Найти название профиля для фильтра, включая записи удалённых подключений. */
    fun label(id: String?) =
        when (id) {
            null -> "Все подключения"
            else -> names[id] ?: "Прежний профиль · " + id.take(6)
        }
    body.item("Подключение", label(trafficProfile)) {
        val choices =
            (listOf(null) + candidates).map { id ->
                label(id) to
                    {
                        trafficProfile = id
                        navigate(TRAFFIC_PAGE)
                    }
            }
        menu("Подключение", choices)
    }
}

/** Сохранить даты без наблюдений на оси времени без подстановки нулевого расхода. */
private fun Main.showTrafficChart(body: LinearLayout, days: List<TrafficDay>) {
    val chart =
        days.map { day ->
            val items =
                day.rows.values.filter { row ->
                    row.key.direction == trafficDirection &&
                        (trafficProfile == null || row.key.profile == trafficProfile)
                }
            day.day to if (items.isEmpty()) null else items.sumOf { it.total }
        }
    val accent =
        when (trafficDirection) {
            "vpn" -> 0xff80b8ff.toInt()
            "proxy" -> 0xffffc178.toInt()
            else -> Mint
        }
    body.add(TrafficChart(this, chart, accent), height = dp(154), top = 13)
}

/** Сгруппировать один и тот же объём по выбранному признаку и сохранить строки без разбивки. */
private fun LinearLayout.trafficDetails(
    name: String,
    selected: List<TrafficRow>,
    key: (TrafficKey) -> String?,
) {
    section(name)
    if (selected.none { key(it.key) != null }) {
        note("Нет данных для разбивки.")
        return
    }
    val totals =
        selected
            .groupBy { key(it.key) ?: "Без разбивки" }
            .toList()
            .sortedByDescending { (_, rows) -> rows.sumOf { it.total } }
    for ((label, items) in totals) {
        val total = TrafficDates.format(items.sumOf { it.total })
        val received = TrafficDates.format(items.sumOf { it.down })
        val sent = TrafficDates.format(items.sumOf { it.up })
        note("$label · $total   ↓ $received   ↑ $sent")
    }
}

/** Отразить действующие пакеты независимо от выбранного интервала графика. */
private fun Main.showBudgets(
    body: LinearLayout,
    budgets: List<TrafficLimit>,
    usage: List<TrafficSeed>,
) {
    body.section("Лимиты подключений")
    val seeds = usage.associateBy { it.profile }
    val limits = budgets.associateBy { it.profile }
    val proxies = data.connections.filter { it.server.isProxy }
    if (proxies.isEmpty()) body.note("Добавьте HTTP/HTTPS-профиль для настройки пакета.")
    for (proxy in proxies) {
        val limit = limits[proxy.id]
        val caption = if (limit == null) "Задать лимит" else seeds.getValue(proxy.id).summary(limit)
        body.item(proxy.name, caption) { editLimit(proxy, limit) }
    }
}

/** Объяснить последствия редактирования ограничений всех зависимых групп. */
private fun Main.editLimit(profile: ConnectionRecord, current: TrafficLimit?) {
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
    val affected = data.affected(setOf(profile.id))
    if (affected.isNotEmpty())
        fields.note("Затронуты группы · " + affected.joinToString { it.name })
    fields.note(
        "1 ГБ = 1 000 000 000 байт. Из-за уже передаваемых данных и задержки измерений расход может немного превысить порог."
    )
    form("Лимит · " + profile.name, fields, "Проверить") {
        val limit =
            if (remove?.isChecked == true) null
            else
                TrafficLimit.fromInput(
                    profile.id,
                    number.text.toString(),
                    start.text.toString(),
                    warning.text.toString(),
                    stop.isChecked,
                )
        confirmLimit(profile.id, limit)
    }
}

/** Сохранить изменение только после показа расхода и последствий для активного сеанса. */
private fun Main.confirmLimit(profile: String, limit: TrafficLimit?) {
    val remaining = data.limits.filterNot { it.profile == profile }
    val next = data.copy(limits = remaining + listOfNotNull(limit))
    val effect =
        if (limit == null) "Лимит будет снят. История сохранится."
        else {
            val seed = Vault.traffic(this).seed(listOf(limit), LocalDate.now()).single()
            seed.summary(limit) +
                if (limit.stop) ". При исчерпании остановятся все передачи этого профиля."
                else ". Только предупреждение. Прокси продолжит работу."
        }
    val deferred =
        if (Tunnel.state.running) "\nИзменение вступит в силу после переподключения." else ""
    confirm("Применить лимит?", effect + deferred, "Сохранить") { save(next, true) }
}
