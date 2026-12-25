// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.graphics.Color
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

/** Постоянные подписи основных разделов в порядке обхода. */
internal val sectionNames = listOf("Обзор", "Подключения", "Маршруты", "Трафик")

/** Определить безопасную команду с учётом наличия профилей и работающего сеанса. */
internal fun Main.connectionAction(): TextView {
    val active = Tunnel.state.running
    val ready = data.current != null || data.managed && !data.single
    val text =
        when {
            active -> "Отключить"
            ready -> "Подключить"
            data.connections.isNotEmpty() -> "Выбрать профиль"
            else -> "Добавить"
        }
    val color = if (active) 0xffacffeb.toInt() else Deep
    val action =
        button(text, true, color) {
            when {
                Tunnel.state.running -> confirmDisconnect()
                active -> navigate(HOME_PAGE)
                ready -> beginConnection()
                data.connections.isEmpty() -> addConnection()
                else -> navigate(PROFILES_PAGE)
            }
        }
    val icon = if (active || ready) R.drawable.ic_power else R.drawable.ic_plus
    action.icon(icon, color)
    if (active) {
        action.background =
            android.graphics.drawable.RippleDrawable(
                android.content.res.ColorStateList.valueOf(0x3351e5c4),
                shape(0xff153c43.toInt(), 10, 0xff42716f.toInt()),
                null,
            )
    }
    return action
}

/**
 * Сохранить одну и ту же кнопку над навигацией, если пользователь прокрутил карточку за край. Место
 * кнопки внутри карточки сохраняется, поэтому содержимое не прыгает при переносе.
 */
internal fun Main.dockAction(container: LinearLayout, scroll: ScrollView, action: TextView) {
    val slot = action.parent as LinearLayout
    val dock = container.add(row())
    dock.gravity = Gravity.CENTER
    dock.setPadding(dp(16), dp(5), dp(16), dp(5))
    dock.visibility = View.GONE
    val location = IntArray(2)
    scroll.setOnScrollChangeListener { _, _, _, _, _ ->
        slot.getLocationInWindow(location)
        val top = location[1]
        scroll.getLocationInWindow(location)
        val outside = top < location[1]
        if (outside && action.parent === slot) {
            slot.minimumHeight = action.height
            slot.removeView(action)
            dock.add(action, Auto)
            dock.visibility = View.VISIBLE
            dock.showSection()
        } else if (!outside && action.parent === dock) {
            dock.removeView(action)
            dock.visibility = View.GONE
            slot.add(action, Auto)
        }
    }
}

/** Разместить постоянную навигацию внизу экрана над системной полосой жестов. */
internal fun Main.navigation(container: LinearLayout, current: Int) {
    container.add(View(this).apply { setBackgroundColor(Border) }, height = dp(1))
    val navigation = container.add(row())
    navigation.setPadding(dp(4), dp(4), dp(4), dp(6))
    navigation.setBackgroundColor(0xff101b2c.toInt())
    val widths = listOf(.86f, 1.32f, 1.08f, .9f)
    for ((index, title) in sectionNames.withIndex()) {
        val selected = index == current
        val color = if (selected) Mint else Soft
        val tab = navigation.add(column(), 0, weight = widths[index])
        tab.gravity = Gravity.CENTER
        tab.minimumHeight = dp(52)
        tab.contentDescription = title
        tab.isSelected = selected
        pressable(tab, Color.TRANSPARENT, 0) { navigate(index) }
        val icon = SectionIcon(this, index, color)
        icon.setPadding(dp(12), dp(2), dp(12), dp(2))
        if (selected) icon.background = shape(0xff1c3e41.toInt(), 9, 0)
        tab.add(icon, dp(48), dp(24))
        tab.add(
            label(title, 11, color).apply {
                gravity = Gravity.CENTER
                setSingleLine(true)
                setAutoSizeTextTypeUniformWithConfiguration(9, 12, 1, TypedValue.COMPLEX_UNIT_DIP)
                minHeight = dp(16)
            },
            top = 3,
        )
    }
}
