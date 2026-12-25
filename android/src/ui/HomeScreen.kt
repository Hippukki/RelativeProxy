// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.text.Layout
import android.view.Gravity
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import java.util.Locale

/**
 * Построить экран подключения и текущих показателей.
 *
 * @param body Контейнер экрана.
 * @return Поле счётчика при активном VPN или null.
 */
internal fun Main.renderHome(body: LinearLayout): TextView? =
    with(body) {
        var counter: TextView? = null
        val status = Tunnel.state
        val profile = applied.current
        val hero = add(FrameLayout(this@renderHome), top = 17)
        hero.addView(Orbit(this@renderHome), FrameLayout.LayoutParams(Full, Full))
        val box = column()
        box.setPadding(dp(18), dp(18), dp(16), dp(19))
        hero.addView(box)
        box.add(label("●   РЕЖИМ  VPN", 12, if (status.running) Mint else Soft, true))
        box.add(label(status.title, 25, Text, true), top = 7)
        box.add(
            label(
                if (status.running) if (data.single) "Одно подключение" else "По правилам"
                else if (profile == null) "Добавьте профиль\nили сканируйте QR-код."
                else "Обычное подключение\nк интернету",
                14,
                Soft,
            ),
            top = 8,
        )
        if (status.detail.isNotEmpty()) add(label(status.detail, 14, Rose), top = 12)
        val metrics = add(column(), top = 12)
        metrics.setPadding(dp(16), dp(11), dp(16), dp(12))
        metrics.background = shape()
        val metricsRow = metrics.add(row()).apply { gravity = Gravity.TOP }

        /**
         * Добавить показатель соединения.
         *
         * @param title Заголовок.
         * @param value Отображаемое значение.
         * @param weight Доля доступной ширины.
         * @return Поле значения показателя.
         */
        fun metric(title: String, value: String, weight: Float): TextView {
            val metricColumn = metricsRow.add(column(), 0, weight = weight)
            metricColumn.add(label(title, 12, Hint))
            return metricColumn.add(label(value, 14, Text, true), top = 4)
        }
        metric("Внешний IP", status.ip, 1.3f)
        metric("Страна", status.countryWithFlag, 1.27f).apply {
            contentDescription = status.country
            textLocale = Locale.forLanguageTag("ru")
            hyphenationFrequency = Layout.HYPHENATION_FREQUENCY_NORMAL
        }
        metric("Пинг", status.delay, .72f)
        if (status.running) counter = metrics.add(label("↓  —       ↑  —", 13, Mint, true), top = 7)
        if (profile != null || data.managed || status.running) {
            if (profile != null)
                item(
                    profile.name,
                    profile.server.description +
                        "   ·   " +
                        if (data.single) "Одно подключение" else "По правилам",
                    true,
                ) {
                    navigate(PROFILES_PAGE)
                }
            add(
                button(if (status.running) "Отключить" else "Подключить", true) {
                    if (status.running)
                        confirm(
                            "Отключить VPN?",
                            "Все маршруты остановятся. Без системной блокировки приложения вернутся к обычной сети.",
                            "Отключить",
                        ) {
                            Tunnel.toggle(this@renderHome)
                        }
                    else beginConnection()
                },
                top = 14,
            )
            section("Управление")
            item("Подключения", "Сохранено  ·  " + data.connections.size) {
                navigate(PROFILES_PAGE)
            }
        } else {
            section("Первое подключение")
            add(
                button(
                    if (data.connections.isEmpty()) "Добавить подключение"
                    else "Выбрать подключение",
                    true,
                ) {
                    if (data.connections.isEmpty()) addConnection() else navigate(PROFILES_PAGE)
                },
                top = 12,
            )
            add(button("Сканировать QR") { scan() }, top = 10)
            if (data.subscriptions.isNotEmpty())
                item("Подписки", "Открыть список") { navigate(PROFILES_PAGE) }
        }
        val unresolved = data.groups.sumOf { g -> g.items.count { it.kind == "windows" } }
        item(
            "Маршруты",
            applied.target(applied.rest) +
                " по умолчанию  ·  " +
                data.groups.sumOf { it.items.size } +
                if (unresolved > 0) "\nБез приложения  ·  " + unresolved else "",
        ) {
            navigate(ROUTES_PAGE)
        }
        val limits =
            applied.limits.filter { lim -> applied.connections.any { it.id == lim.profile } }
        val totals = Vault.traffic(this@renderHome).seed(limits, java.time.LocalDate.now())
        val hint =
            totals
                .mapIndexed { i, seed ->
                    (applied.connections.find { it.id == seed.profile }?.name ?: "Прокси") +
                        " · " +
                        seed.summary(limits[i])
                }
                .joinToString("\n")
                .ifBlank { "Направления, периоды и лимиты" }
        item("Трафик", hint) { navigate(TRAFFIC_PAGE) }
        if (profile != null) item("Сканировать QR", "Получить профили и правила с ПК") { scan() }
        item("Журнал подключений", "События сети и сохранение отчёта") { openJournal() }
        if (profile == null)
            note(
                "Для переноса по Wi-Fi откройте в Desktop «Профили прокси» → «Связать устройство». Телефон и ПК должны быть в одной сети."
            )
        if (status.running) note("Профили и маршруты можно изменить после отключения VPN.")
        counter
    }
