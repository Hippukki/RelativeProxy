// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.util.TypedValue
import android.view.Gravity
import android.widget.LinearLayout

/** Постоянные подписи основных разделов в порядке обхода. */
internal val sectionNames = listOf("Обзор", "Подключения", "Маршруты", "Трафик")

/** Поместить действие сессии и четыре раздела над системной полосой жестов. */
internal fun Main.navigation(container: LinearLayout, current: Int) {
    if (current == HOME_PAGE) {
        val actions = container.add(column())
        actions.setPadding(dp(16), dp(6), dp(16), dp(6))
        val active = Tunnel.state.running
        val ready = data.current != null || data.managed && !data.single
        val text =
            when {
                active -> "Отключить VPN"
                ready -> "Подключить"
                data.connections.isNotEmpty() -> "Выбрать подключение"
                else -> "Добавить подключение"
            }
        actions.add(
            button(text, true) {
                when {
                    active -> confirmDisconnect()
                    ready -> beginConnection()
                    data.connections.isEmpty() -> addConnection()
                    else -> navigate(PROFILES_PAGE)
                }
            }
        )
    }

    val navigation = container.add(row())
    navigation.setPadding(dp(6), dp(5), dp(6), dp(7))
    navigation.setBackgroundColor(Panel)
    val widths = listOf(.86f, 1.32f, 1.08f, .9f)
    for ((index, title) in sectionNames.withIndex()) {
        val selected = index == current
        val color = if (selected) Mint else Soft
        val tab = navigation.add(column(), 0, weight = widths[index])
        tab.gravity = Gravity.CENTER
        tab.minimumHeight = dp(58)
        tab.setPadding(dp(1), dp(6), dp(1), dp(6))
        tab.contentDescription = title
        tab.isSelected = selected
        pressable(tab, if (selected) Selected else Panel, 0) { navigate(index) }
        tab.add(SectionIcon(this, index, color), dp(22), dp(22))
        tab.add(
            label(title, 12, color, selected).apply {
                gravity = Gravity.CENTER
                setSingleLine(true)
                setAutoSizeTextTypeUniformWithConfiguration(9, 13, 1, TypedValue.COMPLEX_UNIT_DIP)
                minHeight = dp(18)
            },
            top = 3,
        )
    }
}
