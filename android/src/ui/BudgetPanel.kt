// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.res.ColorStateList
import android.view.View
import android.widget.LinearLayout
import android.widget.ProgressBar
import java.time.LocalDate
import java.time.format.DateTimeFormatter

/**
 * Пакет с раздельными периодами, своим графиком и переходом в расход выбранного профиля.
 *
 * @param screen Родительский экран.
 * @param parent Область под маршрутами.
 * @param name Имя оплачиваемого профиля.
 * @property limit Ограничение для всех групп, работающих через профиль.
 */
internal class BudgetPanel(
    screen: Main,
    parent: LinearLayout,
    name: String,
    private val limit: TrafficLimit,
) {
    /** Кнопка всей карточки. */
    private val panel = parent.add(screen.column(), top = 13)

    /** Заголовок над полосой расхода. */
    private val header = panel.add(if (screen.largeText) screen.column() else screen.row())

    /** Границы последнего измерения, показанного на карточке. */
    private var period: TrafficPeriod? = null

    init {
        with(screen) {
            panel.setPadding(dp(14), dp(12), dp(14), dp(12))
            pressable(panel, Panel, Border) { period?.let { openPackage(it) } }
            val title = label(name, 14, Text, true).icon(R.drawable.ic_stats, Amber)
            header.add(
                title.limitLines(2),
                if (largeText) Full else 0,
                weight = if (largeText) 0f else 1f,
            )
        }
    }

    /** Общий расход и доступный размер. */
    private val amount =
        header.add(
            screen.label("", 13, Text, true),
            Auto,
            left = if (screen.largeText) 0 else 6,
            top = if (screen.largeText) 5 else 0,
        )

    /** Индикатор заполнения в тысячных долях пакета. */
    private val meter =
        panel.add(
            ProgressBar(screen, null, android.R.attr.progressBarStyleHorizontal).apply {
                max = 1000
                isIndeterminate = false
                progressBackgroundTintList = ColorStateList.valueOf(Outline)
            },
            height = screen.dp(9),
            top = 7,
        )

    /** Область пояснения и миниатюры. */
    private val footer = panel.add(screen.row(), top = 5)

    /** Остаток или причина недоступности. */
    private val caption = footer.add(screen.label("", 12, Soft), 0, weight = 1f)

    /** История без выдуманных значений. */
    private val graph =
        footer.add(
            UsageGraph(screen).apply { visibility = View.GONE },
            screen.dp(88),
            screen.dp(26),
            left = 5,
        )

    init {
        footer.add(screen.symbol(R.drawable.ic_chev, Hint), screen.dp(14), screen.dp(14), left = 5)
    }

    /**
     * Вывести сумму и порог в одной системе единиц. Не смешивать архив устройства с данными
     * оператора.
     */
    fun update(seed: TrafficSeed, days: List<Long?>, blocked: Boolean, interval: TrafficPeriod) {
        period = interval
        val known = !seed.unavailable && days.isNotEmpty()
        val spent = known && seed.used >= limit.bytes
        val warned = known && seed.used * 100.0 >= limit.warn * limit.bytes.toDouble()
        val closed = blocked || limit.stop && (seed.unavailable || spent)
        val tint = if (spent || closed) Rose else Amber
        val volume = TrafficDates.format(limit.bytes)
        val summary =
            if (known) TrafficDates.format(seed.used) + " из " + volume else "Пакет " + volume
        if (amount.text != summary) amount.text = summary
        meter.visibility = if (known) View.VISIBLE else View.GONE
        val value = (1000.0 * seed.used / limit.bytes).toInt().coerceIn(0, 1000)
        if (meter.progress != value) meter.setProgress(value, true)
        if (meter.progressTintList?.defaultColor != tint)
            meter.progressTintList = ColorStateList.valueOf(tint)
        graph.update(if (known) days else emptyList(), tint)
        val message =
            when {
                seed.unavailable && closed -> "Приостановлено · архив недоступен"
                seed.unavailable -> "Расход неизвестен"
                closed -> "Прокси приостановлен"
                !known -> "Нет измерений"
                spent -> "Лимит исчерпан"
                warned ->
                    "Порог ${limit.warn}% · осталось " +
                        TrafficDates.format(limit.bytes - seed.used)
                else -> "Осталось " + TrafficDates.format(limit.bytes - seed.used)
            }
        val start = seed.period.format(DateTimeFormatter.ofPattern("dd.MM"))
        val text = if (caption.context.largeText) "$message\nС $start" else "$message · с $start"
        if (caption.text != text) caption.text = text
        caption.setTextColor(if (closed || warned || seed.unavailable) tint else Soft)
    }
}

/** Выбрать для графика именно тот период и профиль, по которому нажали. */
internal fun Main.openPackage(period: TrafficPeriod) {
    openedPeriod = period
    trafficRange = 2
    trafficDirection = "proxy"
    trafficProfile = period.profile
    billingProfile = period.profile
    navigate(TRAFFIC_PAGE)
}

/** Обновить объёмы групп и пакетов из одного чтения хранилища. */
internal fun Main.budgetSummary(
    body: LinearLayout,
    settings: ClientSettings,
    readings: Map<String, android.widget.TextView>,
) {
    val profiles = settings.connections.associateBy { it.id }
    val limits = settings.limits.filter { it.profile in profiles }
    val cards =
        limits.map { limit ->
            BudgetPanel(this, body, profiles.getValue(limit.profile).name, limit)
        }
    val archive = Vault.traffic(this)
    refreshBudgets = {
        val today = LocalDate.now()
        val usage = TrafficOverview(today)
        val totals = archive.seed(limits, today, usage)
        for ((group, label) in readings) {
            val total = usage.total(group)
            val text = if (total == null) "" else "Сегодня · " + TrafficDates.format(total)
            if (label.text != text) label.text = text
            label.visibility = if (total == null) View.GONE else View.VISIBLE
        }
        val status = Tunnel.state
        for ((index, seed) in totals.withIndex()) {
            if (seed.profile in status.unavailable) seed.unavailable = true
            val interval = TrafficPeriod(limits[index], today, settings.revision)
            cards[index].update(
                seed,
                usage.days(seed.profile),
                seed.profile in status.capped,
                interval,
            )
        }
    }
    refreshBudgets?.invoke()
}
