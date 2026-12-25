// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.widget.LinearLayout

/**
 * Показать список профилей и команды добавления.
 *
 * @param body Контейнер экрана.
 */
internal fun Main.renderProfiles(body: LinearLayout) =
    with(body) {
        note("Выберите профиль для подключения или редактирования.")
        for ((index, profile) in data.profiles.withIndex()) {
            val active = index == data.active
            val title = (if (active) "✓   " else "") + profile.name
            val address = profile.scheme.uppercase() + "  ·  " + profile.host + ":" + profile.port
            item(title, address, active) { if (editable()) showProfileActions(index, profile) }
        }
        add(button("Новый профиль", true) { editProfile(-1) }, top = 18)
        add(button("Сканировать QR") { scan() }, top = 10)
    }

/**
 * Предложить выбор, изменение или удаление профиля.
 *
 * @param index Номер записи.
 * @param profile Выбранный профиль.
 */
private fun Main.showProfileActions(index: Int, profile: Profile) {
    val actions = arrayOf("Выбрать", "Изменить", "Удалить")
    secureDialog(
        AlertDialog.Builder(this).setTitle(profile.name).setItems(actions) { _, action ->
            when (action) {
                0 -> if (save(data.copy(activeId = data.manual[index].id))) navigate(HOME_PAGE)
                1 -> editProfile(index)
                else ->
                    confirm("Удалить профиль?", profile.name, "Удалить") {
                        save(data.removeProfile(index))
                    }
            }
        }
    )
}
