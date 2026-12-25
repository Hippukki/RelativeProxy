// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Intent
import android.provider.Settings
import android.widget.LinearLayout

/** Системные исключения имеют приоритет над любым выбором внутри туннеля. */
internal fun Main.exclusions(body: LinearLayout, settings: ClientSettings) {
    body.section("Приложения вне VPN")
    val names = settings.excludedApps.joinToString { installed[it] ?: it }
    body.item("Системные исключения", names.ifBlank { "Не выбраны" }) { editExclusions() }
    body.note(
        "«Всегда напрямую» оставляет приложение внутри VPN и использует обычный выход. Системное исключение выводит приложение целиком за пределы туннеля, включая DNS и статистику."
    )
    if (names.isNotEmpty()) {
        val state = Tunnel.state
        body.add(
            label(state.exclusionNotice(), 14, if (state.lockdown == true) Rose else Soft),
            top = 9,
        )
        body.add(
            button("Открыть настройки VPN") {
                runCatching { startActivity(Intent(Settings.ACTION_VPN_SETTINGS)) }
                    .onFailure { say("Откройте настройки VPN в Android.") }
            },
            top = 6,
        )
    }
}

/** Выбрать приложения с явным предупреждением о потере контроля над всеми их соединениями. */
internal fun Main.editExclusions() {
    val before = editing
    val choices =
        (installed.keys + before.excludedApps)
            .distinct()
            .filter { it != packageName }
            .sortedBy { installed[it] ?: it }
            .map { it to ((installed[it] ?: "Не найдено") + "\n" + it) }
    if (choices.isEmpty()) {
        say("Не удалось найти приложения с доступным значком запуска.")
        return
    }
    pick("Исключить из VPN", choices, before.excludedApps) { selected ->
        if (before.revision != data.revision) {
            say("Настройки изменились. Повторите выбор.")
        } else if (selected.toSet() != before.excludedApps.toSet()) {
            reviewRoutes(before.copy(excludedApps = selected))
        }
    }
}

/** Перечислить изменения системных исключений и перекрываемых условий перед записью. */
internal fun Main.exclusionChanges(before: ClientSettings, next: ClientSettings): String {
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
