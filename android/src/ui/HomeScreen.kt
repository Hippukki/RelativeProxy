// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.res.ColorStateList
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.TextView
import java.text.DateFormat
import java.time.LocalDate
import java.util.Date

/** Отобразить подтверждённые выходы и бюджеты текущего сеанса, не подменяя их черновиком. */
internal fun Main.renderHome(body: LinearLayout): TextView? {
    val status = Tunnel.state
    val current = applied
    val counter = hero(body, current, status)
    if (status.detail.isNotEmpty()) body.add(label(status.detail, 14, Rose), top = 12)
    if (current.revision != data.revision)
        body.note(
            "Действует прежний сеанс. Сохранённые изменения вступят в силу после переподключения."
        )

    if (current.connections.isEmpty() && !status.running) {
        body.section("Первое подключение")
        body.note(
            "Выберите подписку, добавьте HTTP/HTTPS-прокси вручную или перенесите подключения с компьютера."
        )
        body.add(button("Сканировать QR с ПК", color = Mint) { scan() }, top = 10)
        body.note(
            "На компьютере откройте «Подключения» → «Перенос по QR». Оба устройства должны быть в одной частной сети."
        )
    }
    body.add(button("Проверить маршрут", color = Mint) { verifyRoute() }, top = 12)
    if (current.excludedApps.isNotEmpty()) {
        val title =
            if (status.lockdown == true) "Проверьте системную блокировку" else "Вне системного VPN"
        val names = current.excludedApps.joinToString { installed[it] ?: it }
        body.item(title, names + "\n" + status.exclusionNotice()) { editExclusions() }
        if (status.inactiveExclusions.isNotEmpty())
            body.note(
                "Не найдены при запуске · " +
                    status.inactiveExclusions.joinToString() +
                    ". После установки переподключите VPN."
            )
    }

    budgetSummary(body, current)
    if (current.connections.isNotEmpty() || current.groups.isNotEmpty() || status.running) {
        body.section(if (current.single) "Одно подключение и исключения" else "Маршруты")
        val plan = SessionPlan(current)
        val catalog = ServiceCatalog.read(current.catalog)
        for (group in plan.groups.sortedBy { it.id == ExitRoute.DEFAULT }) showRoute(
            body,
            plan,
            group,
            catalog,
            status,
        )
    }
    current.current?.let { active ->
        body.item("Активный профиль", current.display(active)) { navigate(PROFILES_PAGE) }
    }
    body.item("Журнал подключений", "События сети и сохранение отчёта") { openJournal() }
    return counter
}

/** Статус VPN и сводные счётчики не приписывают один IP одновременно нескольким выходам. */
private fun Main.hero(body: LinearLayout, settings: ClientSettings, status: Status): TextView? {
    val hero = body.add(FrameLayout(this).apply { background = shape(Panel, 20, 0) }, top = 12)
    val compact = resources.configuration.fontScale > 1.25f || status.title.length > 20
    hero.addView(
        Orbit(this).apply { if (compact) alpha = .5f },
        FrameLayout.LayoutParams(Full, Full),
    )
    val box = column()
    box.setPadding(dp(18), dp(18), dp(16), dp(19))
    hero.addView(box)
    val color =
        when {
            status.detail.isNotEmpty() -> 0xffffc178.toInt()
            status.running -> Mint
            else -> Soft
        }
    box.add(label("●   РЕЖИМ  VPN", 12, color, true))
    box.add(label(status.title, 24, Text, true), top = 7)
    val detail =
        when {
            !status.running -> "Обычная сеть устройства"
            settings.single -> "Одно подключение"
            else -> "Проверено выходов · " + status.confirmedExits
        }
    box.add(label(detail, 14, Soft), top = 7)
    return if (status.running) box.add(label("↓  —       ↑  —", 13, Mint, true), top = 9) else null
}

/** Показать назначение, подтверждённую страну и время отдельной пробы. */
private fun Main.showRoute(
    body: LinearLayout,
    plan: SessionPlan,
    group: RouteGroup,
    catalog: ServiceCatalog,
    status: Status,
) {
    val selected = status.selections[group.id]
    val measurement = status.checks[selected]
    val unavailable = selected == ExitRoute.BLOCK || measurement?.available == false || group.paused
    val profile = plan.settings.connections.find { it.id == selected }
    val category =
        when {
            unavailable -> ROUTES_PAGE
            selected == ExitRoute.DIRECT || group.target == "direct" -> HOME_PAGE
            profile?.server?.isProxy == true -> PROFILES_PAGE
            else -> ROUTES_PAGE
        }
    val tint =
        when {
            unavailable -> Rose
            !status.running -> Soft
            category == PROFILES_PAGE -> 0xffffc178.toInt()
            category == HOME_PAGE -> Mint
            else -> 0xff80b8ff.toInt()
        }
    val panel = body.add(row(), top = 9)
    panel.setPadding(dp(13), dp(13), dp(12), dp(13))
    pressable(panel, Panel, Border) { routeActions(group, unavailable) }
    panel.add(SectionIcon(this, category, tint), dp(24), dp(24))
    val labels = panel.add(column(), 0, left = 12, weight = 1f)
    labels.add(label(group.name, 16, Text, true))
    if (group.items.isNotEmpty()) labels.add(label(members(group, catalog), 13, Soft), top = 3)
    val target =
        when {
            !status.running -> plan.settings.target(group)
            selected == null -> "Проверка…"
            else -> plan.describe(selected)
        }
    labels.add(label(target, 14, tint, true), top = 6)
    if (unavailable) {
        val limited =
            plan.routes.find { it.id == group.id }?.servers?.any { it in status.capped } == true
        labels.add(
            label(
                if (limited) "Достигнут лимит · открыть расход" else "Проверьте назначение",
                13,
                Rose,
            ),
            top = 3,
        )
    }
    if (measurement != null) {
        val time = DateFormat.getTimeInstance().format(Date(measurement.time * 1000))
        val reading =
            if (measurement.available) {
                val country = Status(countryCode = measurement.country).countryWithFlag
                country +
                    " · " +
                    measurement.milliseconds +
                    " мс\n" +
                    (measurement.ip ?: "IP неизвестен") +
                    " · " +
                    time
            } else (measurement.failure ?: "Нет ответа") + " · " + time
        labels.add(label(reading, 13, Soft), top = 4)
    }
    panel.add(label("›", 23, Hint), Auto, left = 6)
}

/** Открывать сохранённую версию, если действующий сеанс всё ещё использует старую. */
private fun Main.routeActions(group: RouteGroup, unavailable: Boolean) {
    val editable = data.allGroups.find { it.id == group.id }
    val choices = mutableListOf<Pair<String, () -> Unit>>()
    choices += "Проверить маршрут" to { verifyRoute(group) }
    if (editable != null && (!applied.single || group.alwaysDirect))
        choices += "Изменить назначение" to { editGroup(editable) }
    if (unavailable) {
        choices += "Лимиты и расход" to { navigate(TRAFFIC_PAGE) }
        choices += "Подключения и подписки" to { navigate(PROFILES_PAGE) }
    }
    choices += "Все маршруты" to { navigate(ROUTES_PAGE) }
    menu(group.name, choices)
}

/** Обновить показания пакетов без сброса прокрутки. */
private fun Main.budgetSummary(body: LinearLayout, settings: ClientSettings) {
    val profiles = settings.connections.associateBy { it.id }
    val limits = settings.limits.filter { it.profile in profiles }
    if (limits.isEmpty()) return
    body.section("Расход на устройстве")
    val rows =
        limits.map { limit ->
            val panel = body.add(column(), top = 9)
            panel.setPadding(dp(16), dp(13), dp(16), dp(14))
            pressable(panel, Panel, Border) { navigate(TRAFFIC_PAGE) }
            panel.add(label(profiles.getValue(limit.profile).name, 16, Text, true))
            val caption = panel.add(label("", 14, Soft), top = 5)
            val bar =
                ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal).apply {
                    max = 1000
                    isIndeterminate = false
                    progressTintList = ColorStateList.valueOf(0xffffc178.toInt())
                }
            panel.add(bar, height = dp(8), top = 8)
            caption to bar
        }
    val archive = Vault.traffic(this)
    refreshBudgets = {
        val totals = archive.seed(limits, LocalDate.now())
        for ((index, seed) in totals.withIndex()) {
            val limit = limits[index]
            val (caption, bar) = rows[index]
            val detail = seed.summary(limit)
            if (caption.text != detail) caption.text = detail
            bar.visibility =
                if (seed.unavailable) android.view.View.GONE else android.view.View.VISIBLE
            bar.progress = (1000.0 * seed.used / limit.bytes).toInt().coerceIn(0, 1000)
        }
    }
    refreshBudgets?.invoke()
}
