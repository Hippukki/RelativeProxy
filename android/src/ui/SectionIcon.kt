// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.widget.ImageView

/**
 * Пиктограмма раздела из векторных контуров макета.
 *
 * @param context Контекст текущей темы.
 * @param section Номер раздела в нижнем меню.
 * @param tint Цвет с учётом выбора.
 */
internal class SectionIcon(context: Context, section: Int, tint: Int) : ImageView(context) {
    init {
        val icon =
            when (section) {
                HOME_PAGE -> R.drawable.ic_home
                PROFILES_PAGE -> R.drawable.ic_box
                ROUTES_PAGE -> R.drawable.ic_router
                else -> R.drawable.ic_stats
            }
        setImageResource(icon)
        setColorFilter(tint)
        scaleType = ScaleType.FIT_CENTER
        importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO
    }
}
