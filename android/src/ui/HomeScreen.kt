// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.graphics.drawable.GradientDrawable
import android.view.Gravity
import android.widget.Chronometer
import android.widget.LinearLayout
import android.widget.TextView
import java.text.DateFormat
import java.time.LocalDate
import java.util.Date

/**
 * Показать действующие выходы и бюджеты без подмены сохранённым черновиком. Команда подключения
 * переносится над навигацией, когда её исходное место пропадает из вида.
 */
internal fun Main.renderHome(body: LinearLayout, action: TextView): TextView? {
    val status = Tunnel.state
    val current = applied
    val plan = SessionPlan(current)
    val counter = hero(body, plan, status, action)
    if (status.detail.isNotEmpty() && (!status.running || status.detail.length > 82))
        body.notice(status.detail, Rose)
    if (current.revision == data.revision)
        catalogs.notice(data)?.let { body.notice("$it Маршруты → Каталог.", Sky) }
    if (current.revision != data.revision)
        body.notice(
            "Действует прежний сеанс. Изменения вступят в силу после переподключения.",
            Amber,
        )
    if (current.excludedApps.isNotEmpty() && status.lockdown == true)
        body.notice(status.exclusionNotice(), Rose)

    if (current.connections.isEmpty() && current.groups.isEmpty() && !status.running) {
        body.section("Первое подключение")
        body.note(
            "Вставьте ссылку на подписку, добавьте HTTP/HTTPS-прокси или перенесите подключения с компьютера."
        )
        body.item("Сканировать QR с ПК", "Оба устройства должны быть в одной частной сети.") {
            scan()
        }
    } else {
        val readings = renderDestinations(body, plan, status)
        budgetSummary(body, current, readings)
        val links = body.add(if (largeText) column() else row(), top = 2)
        links.gravity = Gravity.CENTER
        links.add(link("Проверить маршрут", R.drawable.ic_search) { verifyRoute() }, Auto)
        if (!largeText) links.add(android.view.View(this), 0, height = 1, weight = 1f)
        links.add(link("Сканировать QR", R.drawable.ic_qr) { scan() }, Auto)
    }
    showExclusions(body, current, status)
    current.current?.let { active ->
        body.item("Активный профиль", current.display(active)) { navigate(PROFILES_PAGE) }
    }
    body.item("Журнал подключений", "События сети и сохранение журнала") { openJournal() }
    return counter
}

/** Отделить исключения системы от правил прямого выхода внутри VPN. */
private fun Main.showExclusions(body: LinearLayout, settings: ClientSettings, status: Status) {
    if (settings.excludedApps.isEmpty()) return
    val names = settings.excludedApps.joinToString { installed[it] ?: it }
    val title =
        if (status.lockdown == true) "Проверьте системную блокировку" else "Вне системного VPN"
    body.item(title, names + "\n" + status.exclusionNotice()) { editExclusions() }
    if (status.inactiveExclusions.isNotEmpty())
        body.notice(
            "Не найдены при запуске · " +
                status.inactiveExclusions.joinToString() +
                ". После установки переподключите VPN.",
            Amber,
        )
}

/** Показать сеанс и общий маршрут. При сбое пиктограмма, цвет и текст меняются вместе. */
private fun Main.hero(
    body: LinearLayout,
    plan: SessionPlan,
    status: Status,
    action: TextView,
): TextView? {
    val warning = status.detail.isNotEmpty()
    val hero = body.add(column(), top = 5)
    hero.background = heroBackground(status.running, warning)
    hero.clipToOutline = true
    hero.setPadding(dp(16), dp(14), if (largeText) dp(13) else 0, 0)
    val counter = addSessionTime(hero, status, warning)
    if (!largeText) counter?.setPadding(0, 0, dp(13), 0)
    // Скорость занимает всю ширину. Для увеличенного текста оставляем всю карточку под подписи.
    val content = hero.add(row())
    val box = content.add(column(), 0, weight = 1f)
    box.setPadding(0, 0, 0, dp(13))
    if (!largeText) {
        val layer = globeLayer
        // На узком экране оставляем место заголовку и кнопке с учётом системного шрифта.
        val wide = resources.configuration.screenWidthDp >= 360 && resources.configuration.fontScale <= 1f
        content.add(Orbit(this, layer, layer.globe.active(plan, status)), 0, Full, weight = if (wide) .86f else .62f)
    }
    box.add(label(status.title, if (status.title.length > 20) 21 else 24, Text, true), top = 8)
    val summary = homeSummary(plan, status)
    val info = box.add(label(summary, 13, if (warning) Amber else Soft), Auto, top = 5)
    val fallback = plan.groupsById[ExitRoute.DEFAULT]
    if (fallback != null) {
        info.isFocusable = true
        info.setOnClickListener {
            val stopped =
                status.decisions.filterValues { it.selected == ExitRoute.BLOCK }.keys.singleOrNull()
            val affected = plan.groupsById[stopped]
            when {
                !warning -> routeActions(fallback)
                affected != null -> routeActions(affected)
                else -> navigate(ROUTES_PAGE)
            }
        }
    }
    box.add(row(), top = 10).add(action, Auto)
    return counter
}

/** Разместить время текущего сеанса и оставить место для показаний трафика. */
private fun Main.addSessionTime(box: LinearLayout, status: Status, warning: Boolean): TextView? {
    val tint =
        when {
            warning -> Amber
            status.running -> Mint
            else -> Soft
        }
    val kicker = box.add(row())
    kicker.add(android.view.View(this).apply { background = shape(tint, 6, 0) }, dp(7), dp(7))
    kicker.add(label("VPN", 11, tint, true).apply { letterSpacing = .09f }, Auto, left = 8)
    if (status.running && Tunnel.startedAt > 0) {
        kicker.add(
            Chronometer(this).apply {
                base = Tunnel.startedAt
                format = " /   %s"
                includeFontPadding = false
                textSize = 11f
                setTextColor(tint)
                start()
            },
            Auto,
            left = 6,
        )
    }
    if (!status.running) return null
    return kicker.add(label("", 11, Text), 0, left = 10, weight = 1f)
}

/** Подобрать фон состояния независимо от иллюстрации и размеров текста. */
private fun Main.heroBackground(active: Boolean, warning: Boolean): GradientDrawable {
    val colors =
        when {
            warning -> intArrayOf(0xff302628.toInt(), 0xff142833.toInt())
            active -> intArrayOf(0xff152b3c.toInt(), 0xff0b484f.toInt())
            else -> intArrayOf(0xff1d2a3c.toInt(), 0xff182333.toInt())
        }
    val edge =
        when {
            warning -> 0xff664e3e.toInt()
            active -> 0xff24515c.toInt()
            else -> Outline
        }
    return GradientDrawable(GradientDrawable.Orientation.TL_BR, colors).apply {
        cornerRadius = dp(17).toFloat()
        setStroke(dp(1), edge)
    }
}

/** Подписать общий маршрут только после подтверждения ядром. */
private fun Main.homeSummary(plan: SessionPlan, status: Status): String {
    if (!status.running) return "Обычная сеть устройства"
    val stopped = status.decisions.values.singleOrNull { it.selected == ExitRoute.BLOCK }
    if (stopped?.accountingUnavailable == true) return "Учёт недоступен · проверьте хранилище"
    if (stopped?.limitedProfile != null) return plan.settings.stopReason(stopped)
    if (status.detail.isNotEmpty())
        return if (status.detail.length <= 82) status.detail else "Проверьте состояние маршрутов"
    val output = status.selections[ExitRoute.DEFAULT] ?: return "Ожидаем проверку выходов"
    val name = plan.settings.connections.find { it.id == output }?.name ?: plan.describe(output)
    val title = if (plan.settings.single) "Подключение" else "Остальной трафик"
    // В узкой колонке переносим назначение целиком, не оставляя разделитель в конце строки.
    val stacked = !largeText && resources.configuration.screenWidthDp < 420
    return if (stacked) "$title\n$name" else "$title · $name"
}

/**
 * Разместить активные направления над шкалой, повторяя общий маршрут только при отдельном выходе.
 */
private fun Main.renderDestinations(
    body: LinearLayout,
    plan: SessionPlan,
    status: Status,
): Map<String, TextView> {
    val settings = plan.settings
    val catalog = ServiceCatalog.read(settings.catalog)
    val title = if (settings.single) "Подключение" else "Маршруты"
    body.heading(title, link("Настроить", R.drawable.ic_arrow) { navigate(ROUTES_PAGE) })
    val rows = body.card(top = 0)
    val usage = mutableMapOf<String, TextView>()
    val directShown = plan.groups.any { it.id != ExitRoute.DEFAULT && it.target == "direct" }
    for (group in plan.groups.sortedBy { it.id == ExitRoute.DEFAULT }) {
        val output = liveLabel(plan, group, status)
        val fallback = group.id == ExitRoute.DEFAULT
        if (
            fallback &&
                directShown &&
                group.target == "direct" &&
                !output.failed &&
                (!status.running || status.selections[group.id] == ExitRoute.DIRECT)
        )
            continue
        val subtitle = if (fallback) "Без отдельных правил" else members(group, catalog)
        usage[group.id] = routeLine(rows, group, subtitle, output) { routeActions(group) }
    }
    return usage
}

/**
 * Использовать страну именно выбранного выхода. При неудачной проверке удалить прежние значения.
 */
private fun liveLabel(plan: SessionPlan, group: RouteGroup, status: Status): RouteLabel {
    val settings = plan.settings
    if (group.paused) return interrupted("Выберите замену")
    if (!status.running) {
        val intended = settings.ruleLabel(group)
        val profile = settings.planned(group) ?: return intended
        val country = Status(countryCode = profile.country).country ?: intended.title
        return intended.copy(title = country, detail = profile.shortName())
    }
    val decision =
        status.decisionFor(settings, group.id)
            ?: return RouteLabel("Проверка…", "Ожидаем выход", R.drawable.ic_router, Sky)
    val output = decision.selected
    if (output == ExitRoute.BLOCK) {
        return when {
            decision.accountingUnavailable -> interrupted("Архив недоступен", true)
            decision.limitedProfile != null -> interrupted("Лимит исчерпан", true)
            else -> interrupted(decision.reason)
        }
    }

    val measurement = status.checks[output]
    if (measurement?.available == false)
        return RouteLabel("Нет ответа", "Проверьте сеть", R.drawable.ic_warn, Amber, failed = true)
    if (output == ExitRoute.DIRECT) return directLabel(group, measurement?.milliseconds)
    val profile = settings.connections.find { it.id == output } ?: return interrupted("Нет профиля")
    return measuredLabel(group, profile, measurement)
}

/** Уточнить, запланирован ли прямой выход или выбран после сбоя. */
private fun directLabel(group: RouteGroup, delay: Int?): RouteLabel {
    val detail =
        when {
            group.alwaysDirect -> "Всегда напрямую"
            group.target == "direct" -> "Обычная сеть"
            else -> "Прямой резерв"
        }
    return RouteLabel("Напрямую", detail, group.icon(true, false), Mint, latency = delay)
}

/** Подписать проверенный профиль и не показывать устаревшую страну, пока идёт измерение. */
private fun measuredLabel(
    group: RouteGroup,
    profile: ConnectionRecord,
    measurement: ExitReading?,
): RouteLabel {
    val proxy = profile.server.isProxy
    val country =
        if (measurement == null) "Проверка…"
        else
            Status(countryCode = measurement.country).let { location ->
                if (location.country == null) "Страна неизвестна" else location.countryWithFlag
            }
    return RouteLabel(
        country,
        profile.shortName(),
        group.icon(false, proxy),
        if (proxy) Amber else Sky,
        latency = measurement?.milliseconds,
    )
}

/** Показать подробности проверки с отметкой времени и команды восстановления выбранной группы. */
private fun Main.routeActions(group: RouteGroup) {
    val status = Tunnel.state
    val plan = SessionPlan(applied)
    val current = plan.groupsById[group.id] ?: return
    val decision = status.decisionFor(plan.settings, group.id)
    val output = decision?.selected
    val measurement = status.checks[output]
    val unavailable = output == ExitRoute.BLOCK || measurement?.available == false || current.paused
    val editable = data.allGroups.find { it.id == group.id }
    val choices = mutableListOf<Pair<String, () -> Unit>>()
    choices += "Проверить маршрут" to { verifyRoute(current) }
    if (editable != null && (!applied.single || current.alwaysDirect))
        choices += "Изменить назначение" to { editGroup(editable) }
    if (unavailable) {
        val limit = plan.settings.limits.find { it.profile == decision?.limitedProfile }
        if (limit != null) {
            val period = TrafficPeriod(limit, LocalDate.now(), plan.settings.revision)
            choices += "Лимиты и расход" to { openPackage(period) }
        } else choices += "Проверить подключения" to { navigate(PROFILES_PAGE) }
    }
    choices += "Все маршруты" to { navigate(ROUTES_PAGE) }

    val details = buildString {
        if (current.items.isNotEmpty())
            appendLine(members(current, ServiceCatalog.read(applied.catalog)))
        appendLine(
            if (status.running && output != null) plan.describe(output) else applied.target(current)
        )
        if (decision != null && output == ExitRoute.BLOCK)
            appendLine(plan.settings.stopReason(decision))
        if (measurement != null) {
            val time = DateFormat.getDateTimeInstance().format(Date(measurement.time * 1000))
            if (measurement.available) {
                val country = Status(countryCode = measurement.country).countryWithFlag
                appendLine("$country · ${measurement.milliseconds} мс")
                appendLine(measurement.ip ?: "IP неизвестен")
            } else appendLine(measurement.failure ?: "Нет ответа")
            appendLine("Проверено · $time")
        }
        append(applied.failure(current))
    }
    menu(current.name, choices, details)
}
