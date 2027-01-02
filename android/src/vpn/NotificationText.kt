// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/** Не включать в системные уведомления имена профилей, приложений, групп и сетевые адреса. */
internal fun Status.notificationDetail(): String? {
    val blocked = decisions.values.count { !it.pending && it.selected == ExitRoute.BLOCK }
    return when {
        unavailable.isNotEmpty() -> "Расход недоступен. Проверьте хранилище и состояние пакетов."
        blocked > 0 -> "Остановлено маршрутов · $blocked. Откройте обзор и проверьте выходы."
        detail.isNotEmpty() -> "Откройте обзор, чтобы проверить состояние VPN."
        confirmedExits > 0 -> "Проверено выходов · $confirmedExits"
        else -> null
    }
}

/** Порог срабатывает на пересечении, фактическое потребление может быть выше. */
internal fun TrafficLimit.warningText(): String {
    val result =
        if (stop) "По достижении лимита профиль приостанавливается."
        else "Автоматическая остановка выключена."
    return "Потрачено не менее $warn% пакета. $result Откройте «Трафик», чтобы проверить остаток."
}
