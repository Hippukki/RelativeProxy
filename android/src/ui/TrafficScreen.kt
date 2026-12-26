// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.text.InputType
import android.view.Gravity
import android.view.View
import android.widget.CheckBox
import android.widget.LinearLayout
import java.time.LocalDate
import java.time.format.DateTimeFormatter

/** Отобразить собственный расход пакета с учётом даты начала периода и доступности истории. */
internal fun TrafficSeed.summary(limit: TrafficLimit): String {
    if (unavailable)
        return "История недоступна · " +
            if (limit.stop) "подключение приостановлено" else "расход неизвестен"
    if (!recorded && used == 0L)
        return "Пакет " + TrafficDates.format(limit.bytes) + " · нет данных о расходе"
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
    val snapshot = applied
    openedPeriod = openedPeriod?.takeIf { it.current(snapshot, today) }
    val names = snapshot.connections.associate { it.id to it.name }
    val budgets = snapshot.limits.filter { it.profile in names }
    val from = selectTrafficPeriod(body, today, budgets, names)
    val days = runCatching { archive.range(from, openedPeriod?.end ?: today) }.getOrNull()
    val selected =
        if (days == null) {
            body.notice("Не удалось прочитать историю. Проверьте доступ к хранилищу.", Rose)
            emptyList()
        } else showTraffic(body, days, names)

    showBudgets(body, budgets, archive.seed(budgets, today))
    if (selected.isNotEmpty()) showBreakdown(body, selected)
    for (source in data.subscriptions) body.item(source.name, "Данные поставщика") {
        info(source.name, source.summary())
    }
    body.note(
        "Это оценка на данном устройстве. Строки разных разбивок описывают один и тот же объём. " +
            "Служебные запросы учитываются при наличии данных. Трафик приложений вне VPN не учтён. " +
            "Счётчик провайдера может отличаться."
    )
}

/** Выбрать календарный или расчётный период и вернуть первую дату графика. */
private fun Main.selectTrafficPeriod(
    body: LinearLayout,
    today: LocalDate,
    budgets: List<TrafficLimit>,
    names: Map<String, String>,
): LocalDate {
    val billing = budgets.find { it.profile == billingProfile } ?: budgets.firstOrNull()
    billingProfile = billing?.profile
    val start = openedPeriod?.start ?: TrafficDates.period(today, billing?.day ?: 1)
    val period =
        if (billing == null) "Месяц" else "С " + start.format(DateTimeFormatter.ofPattern("dd.MM"))
    body.segments(listOf("Сегодня", "7 дней", period), trafficRange) { choice ->
        openedPeriod = null
        trafficRange = choice
        navigate(TRAFFIC_PAGE)
    }
    if (trafficRange == 0) return today
    if (trafficRange == 1) return today.minusDays(6)
    if (billing != null && budgets.size > 1) {
        body.item("Расчётный период", names.getValue(billing.profile)) {
            val choices =
                budgets.map { limit ->
                    names.getValue(limit.profile) to
                        {
                            openedPeriod = null
                            billingProfile = limit.profile
                            trafficProfile = null
                            navigate(TRAFFIC_PAGE)
                        }
                }
            menu("Период профиля", choices)
        }
    }
    return start
}

/** Показать суммы по всем направлениям до применения фильтра профиля. */
private fun Main.showTraffic(
    body: LinearLayout,
    days: List<TrafficDay>,
    names: Map<String, String>,
): List<TrafficRow> {
    val directions = days.flatMap { it.rows.values }.groupBy { it.key.direction }
    val sections = mapOf("proxy" to "Прокси", "vpn" to "VPN", "direct" to "Напрямую")
    val grid = body.add(if (largeText) column() else row(), top = 12)
    for ((key, title) in sections) {
        val total = directions[key]?.sumOf { it.total }
        metric(grid, key, title, TrafficDates.format(total))
    }
    val rows = directions[trafficDirection].orEmpty()
    val profiles = rows.map { it.key.profile }.distinct().toMutableList()
    trafficProfile?.takeIf { it !in profiles && it in names }?.let(profiles::add)
    selectTrafficProfile(body, profiles, names)
    val selected = rows.filter { trafficProfile == null || it.key.profile == trafficProfile }
    if (selected.isEmpty()) {
        body.notice("За выбранный период нет данных.")
        return selected
    }
    val server = selected.map { it.key.profile }.distinct().singleOrNull()
    val profile = applied.connections.find { it.id == server }
    val title =
        if (profile == null) sections.getValue(trafficDirection)
        else profile.name + " · " + profile.server.description
    showTrafficChart(body, title, days, selected)
    return selected
}

/** Выбрать цвет направления без зависимости от его позиции. */
private fun trafficAccent(key: String) =
    when (key) {
        "proxy" -> Amber
        "vpn" -> Sky
        else -> Mint
    }

/** Разместить сравнение трёх направлений в ряд или крупными строками. */
private fun Main.metric(grid: LinearLayout, key: String, title: String, amount: String) {
    val accent = trafficAccent(key)
    val selected = trafficDirection == key
    val first = grid.childCount == 0
    val panel =
        if (largeText) grid.add(row(), top = if (first) 0 else 6)
        else grid.add(column(), 0, left = if (first) 0 else 6, weight = 1f)
    panel.setPadding(dp(9), dp(10), dp(8), dp(10))
    panel.minimumHeight = dp(if (largeText) 56 else 72)
    panel.isSelected = selected
    panel.contentDescription = "$title · $amount"
    pressable(panel, Panel, if (selected) accent else Border) {
        trafficDirection = key
        trafficProfile = null
        navigate(TRAFFIC_PAGE)
    }
    val legend = panel.add(row(), if (largeText) 0 else Full, weight = if (largeText) 1f else 0f)
    legend.add(View(this).apply { background = shape(accent, 2, 0) }, dp(7), dp(7))
    legend.add(label(title, 12, accent), 0, left = 4, weight = 1f)
    val number = label(amount, if (largeText) 14 else 17, Text, true)
    if (!largeText) {
        number.setSingleLine(true)
        number.setAutoSizeTextTypeUniformWithConfiguration(
            11,
            17,
            1,
            android.util.TypedValue.COMPLEX_UNIT_SP,
        )
        number.minHeight = dp(23)
    }
    panel.add(number, if (largeText) Auto else Full, top = if (largeText) 0 else 6)
}

/** Вывести ровно один разрез одного и того же расхода. */
private fun Main.showBreakdown(body: LinearLayout, rows: List<TrafficRow>) {
    body.segments(listOf("Группы", "Сервисы", "Приложения"), trafficBreakdown) { choice ->
        trafficBreakdown = choice
        navigate(TRAFFIC_PAGE)
    }
    if (trafficBreakdown == 0) {
        body.trafficTotals(applied.trafficGroups(rows))
    } else {
        body.trafficDetails(rows) { key ->
            if (trafficBreakdown == 1) key.service else key.app?.let { installed[it] ?: it }
        }
    }
}

/** Сбросить фильтр при смене периода, если прежний профиль в нём отсутствует. */
private fun Main.selectTrafficProfile(
    body: LinearLayout,
    candidates: List<String>,
    names: Map<String, String>,
) {
    if (trafficProfile !in candidates) trafficProfile = null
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
private fun Main.showTrafficChart(
    body: LinearLayout,
    title: String,
    days: List<TrafficDay>,
    rows: List<TrafficRow>,
) {
    val chart =
        days.map { day ->
            val items =
                day.rows.values.filter { row ->
                    row.key.direction == trafficDirection &&
                        (trafficProfile == null || row.key.profile == trafficProfile)
                }
            day.day to if (items.isEmpty()) null else items.sumOf { it.total }
        }
    val accent = trafficAccent(trafficDirection)
    val panel = body.card(13)
    panel.setPadding(dp(14), dp(13), dp(14), dp(13))
    val heading = panel.add(if (largeText) column() else row())
    val total = TrafficDates.format(rows.sumOf { it.total })
    heading.add(
        label(title, 14, Text, true).limitLines(2),
        if (largeText) Full else 0,
        weight = if (largeText) 0f else 1f,
    )
    val reading = heading.add(label(total, 14, accent, true), Auto, left = if (largeText) 0 else 5)
    reading.maxWidth = dp(if (largeText) 240 else 155)
    if (days.size > 1)
        panel.add(
            TrafficChart(this, chart, accent) { amount -> reading.text = amount ?: total },
            height = dp(168),
            top = 10,
        )
    showTotals(panel, rows)
}

/** Отделить приём от передачи под графиком с учётом крупного текста. */
private fun Main.showTotals(panel: LinearLayout, rows: List<TrafficRow>) {
    val received = TrafficDates.format(rows.sumOf { it.down })
    val sent = TrafficDates.format(rows.sumOf { it.up })
    val footer = panel.add(if (largeText) column() else row(), top = 9)
    footer.add(
        label("↓  $received", 13, Text, true).apply { contentDescription = "Получено $received" },
        if (largeText) Full else 0,
        weight = if (largeText) 0f else 1f,
    )
    footer.add(
        label("↑  $sent", 13, Text, true).apply {
            gravity = if (largeText) Gravity.START else Gravity.END
            contentDescription = "Отправлено $sent"
        },
        if (largeText) Full else 0,
        weight = if (largeText) 0f else 1f,
    )
}

/** Сгруппировать один и тот же объём по выбранному признаку и сохранить строки без разбивки. */
private fun LinearLayout.trafficDetails(selected: List<TrafficRow>, key: (TrafficKey) -> String?) {
    if (selected.none { key(it.key) != null }) {
        note("Нет данных для разбивки.")
        return
    }
    trafficTotals(selected.groupBy { key(it.key) ?: "Без разбивки" }.toList())
}

/** Не объединять повторно одноимённые группы после присвоения подписей. */
private fun LinearLayout.trafficTotals(totals: List<Pair<String, List<TrafficRow>>>) {
    for ((label, items) in totals.sortedByDescending { (_, rows) -> rows.sumOf { it.total } }) {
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
    if (budgets.size > 1) body.section("Лимиты подключений")
    val seeds = usage.associateBy { it.profile }
    val limits = budgets.associateBy { it.profile }
    val proxies =
        data.connections.filter { it.server.isProxy }.sortedByDescending { it.id == trafficProfile }
    val unavailable = Tunnel.state.unavailable
    if (proxies.isEmpty()) body.note("Добавьте HTTP/HTTPS-профиль для настройки пакета.")
    for (proxy in proxies) {
        val limit = limits[proxy.id]
        val caption =
            when {
                limit == null -> "Задать лимит"
                proxy.id in unavailable -> "Приостановлено · архив недоступен"
                else -> seeds.getValue(proxy.id).summary(limit)
            }
        val editable = data.limits.find { it.profile == proxy.id }
        val panel = body.card(12).listRow { editLimit(proxy, editable) }
        panel.tile(R.drawable.ic_stats, Amber)
        val labels = panel.add(column(), 0, left = 10, weight = 1f)
        labels.add(label(proxy.name, 14, Text, true))
        labels.add(label(caption, 12, Soft), top = 4)
        if (editable != limit)
            labels.add(label("Изменения после переподключения", 12, Amber), top = 4)
        panel.add(symbol(R.drawable.ic_chev, Hint), dp(14), dp(14), left = 5)
    }
}

/** Объяснить последствия редактирования ограничений всех зависимых групп. */
private fun Main.editLimit(profile: ConnectionRecord, current: TrafficLimit?) {
    val fields = column()
    if (current != null) {
        val seed = Vault.traffic(this).seed(listOf(current), LocalDate.now()).single()
        fields.notice(seed.summary(current))
    }
    val number = fields.limitSize(current)
    val start = fields.limitInteger("День начала периода", "1–31", current?.day ?: 1, 2)
    val warning = fields.limitInteger("Предупредить при расходе, %", "80", current?.warn ?: 80, 3)
    val stop = fields.limitOption("Останавливать передачи при 100%", current?.stop ?: true)
    val remove = current?.let { fields.limitOption("Снять лимит без удаления истории", false) }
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

/** Перевести байты в десятичные гигабайты без округления исходного лимита. */
private fun LinearLayout.limitSize(current: TrafficLimit?) =
    field(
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

/** Ограничить ввод дня периода и порога предупреждения целыми числами. */
private fun LinearLayout.limitInteger(title: String, hint: String, value: Int, length: Int) =
    field(title, hint, value.toString(), length, InputType.TYPE_CLASS_NUMBER)

/** Добавить самостоятельный переключатель к черновику лимита. */
private fun LinearLayout.limitOption(title: String, checked: Boolean) =
    add(
        CheckBox(context).apply {
            text = title
            isChecked = checked
            setTextColor(Text)
        },
        top = 7,
    )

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
