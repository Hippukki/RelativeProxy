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
        "Вне системного VPN",
        "Проверить изменения",
        cancel = true,
        secure = true,
        commit = {
            selected.toSet() == before.excludedApps.toSet() ||
                reviewRoutes(before.copy(excludedApps = selected))
        },
    ) {
        Caption(
            "«Всегда напрямую» оставляет приложение в VPN. Системное исключение выводит его из туннеля вместе с DNS и статистикой."
        )
        Notice(status.exclusionNotice(), if (status.lockdown == true) Rose else Sky)
        Picker(
            "Исключённые приложения",
            selected.joinToString { installed[it] ?: it }.ifBlank { "Выбрать приложения" },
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
