// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.layout.*
import androidx.compose.material3.*
import androidx.compose.runtime.*

/** В отличие от прямого назначения это выводит весь трафик приложения из системного VPN. */
internal suspend fun Client.editExclusions() {
    val before = data
    var selected by mutableStateOf(before.excludedApps)
    sheets.show(
        "Приложения вне VPN",
        "Проверить изменения",
        cancel = true,
        secure = true,
        commit = {
            selected.toSet() == before.excludedApps.toSet() ||
                reviewRoutes(before.copy(excludedApps = selected))
        },
    ) {
        Heading("Когда нужно исключение")
        Caption("Выберите приложение, если оно должно полностью обходить VPN. Правила сайтов, DNS и учёт трафика Relative Proxy для него отключатся.")
        Caption("Чтобы сохранить правила и статистику, выберите «Напрямую» в маршрутах.")
        Notice(status.exclusionNotice(), if (status.lockdown == true) Rose else Sky)
        Picker(
            "Исключённые приложения",
            when {
                selected.isEmpty() -> "Выбрать приложения"
                selected.size > 2 -> "Выбрано · " + selected.size
                else -> selected.joinToString { installed[it] ?: it }
            },
        ) {
            launch {
                chooseMany("Исключить из VPN", applications(selected), selected)?.let {
                    selected = it
                }
            }
        }
        Action("Открыть настройки VPN", icon = R.drawable.ic_settings) {
            system(DeviceAction.VpnSettings)
        }
    }
}

/** Перечислить изменения системных исключений и перекрываемых условий перед записью. */
internal fun Client.exclusionChanges(before: ClientSettings, next: ClientSettings): String {
    val added = next.excludedApps - before.excludedApps.toSet()
    val restored = before.excludedApps - next.excludedApps.toSet()
    if (added.isEmpty() && restored.isEmpty()) return ""
    return buildString {
        if (added.isNotEmpty()) {
            append("За пределы VPN · " + added.joinToString { installed[it] ?: it } + ".\n")
            append(
                "Все правила сайтов и приложений перестанут действовать для этих пакетов. Трафик не будет учитываться. "
            )
            append(
                "Банк всё ещё может обнаружить активный VPN. " +
                    Tunnel.state.exclusionNotice() +
                    "\n"
            )
        }
        if (restored.isNotEmpty()) {
            append(
                "Снова через правила VPN · " + restored.joinToString { installed[it] ?: it } + ". "
            )
            append("Возможен расход платного подключения.\n")
        }
        val affected =
            next.groups.filter { group ->
                group.items.any {
                    it.kind == "android" && (it.name in added || it.name in restored)
                }
            }
        if (affected.isNotEmpty())
            append("Затронуты группы · " + affected.joinToString { it.name } + ".\n")
        append("\n")
    }
}
