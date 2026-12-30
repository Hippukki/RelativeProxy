// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.ui.graphics.Color

/**
 * Две строки назначения для списка правил и обзора.
 *
 * @property title Страна, тип назначения либо состояние ошибки.
 * @property detail Короткое имя выбранного профиля или причина остановки.
 * @property icon Значок правила.
 * @property accent Цвет категории.
 * @property failed Нет доступного выхода.
 * @property latency Задержка подтверждённого выхода в миллисекундах.
 */
internal data class RouteLabel(
    val title: String,
    val detail: String,
    val icon: Int,
    val accent: Color,
    val failed: Boolean = false,
    val latency: Int? = null,
)

/**
 * Использовать имя, заданное пользователем, только для подписи. Символ зависит от состава правила.
 */
internal fun RouteGroup.icon(direct: Boolean, proxy: Boolean): Int =
    when {
        alwaysDirect -> R.drawable.ic_shield
        direct -> R.drawable.ic_globe
        items.any { it.kind == "service" && (it.name == "youtube" || it.name == "twitch") } ->
            R.drawable.ic_play
        proxy -> R.drawable.ic_brief
        else -> R.drawable.ic_layers
    }

/** Подписать профиль без идентификаторов и реквизитов. */
internal fun ConnectionRecord.shortName() = (if (server.isProxy) "Прокси" else "VPN") + " · " + name

/** Различить явно закреплённый профиль и список кандидатов до подключения. */
internal fun ClientSettings.planned(group: RouteGroup): ConnectionRecord? {
    val profile =
        when (group.target) {
            "profile" -> group.ref
            "pool" -> {
                val pool = pools.find { it.id == group.ref } ?: return null
                return connections.find {
                    it.id == pool.pin && (pool.country == null || it.country == pool.country)
                }
            }
            else -> null
        }
    return connections.find { it.id == profile }
}

/** Получить короткое название направления без ложного обещания типа сервера в смешанном наборе. */
internal fun ClientSettings.ruleLabel(group: RouteGroup): RouteLabel {
    if (group.disabled) return RouteLabel("Отключена", target(group), R.drawable.ic_layers, Hint)
    if (group.paused) return RouteLabel("Заблокировано", "Передача остановлена", R.drawable.ic_shield, Rose)
    if (group.target == "direct")
        return RouteLabel(
            "Напрямую",
            if (group.alwaysDirect) "Всегда напрямую" else "Обычная сеть",
            group.icon(true, false),
            Mint,
        )
    val profile = planned(group)
    if (profile != null) {
        val proxy = profile.server.isProxy
        return RouteLabel(
            if (proxy) "Прокси" else "VPN",
            profile.name,
            group.icon(false, proxy),
            if (proxy) Amber else Sky,
        )
    }
    if (group.target != "pool") return interrupted("Выберите профиль")
    val pool = pools.find { it.id == group.ref } ?: return interrupted("Нет серверов")
    if (pool.pin != null) return interrupted("Нет закреплённого сервера")
    val selected = pool.members.toSet()
    val allowed = connections.filter {
        it.id in selected && (pool.country == null || it.country == pool.country)
    }
    if (allowed.isEmpty()) return interrupted("Нет серверов")
    val types = allowed.map { it.server.isProxy }.distinct()
    val title =
        when (types.singleOrNull()) {
            true -> "Прокси"
            false -> "VPN"
            null -> "Серверы"
        }
    val proxy = types.singleOrNull() == true
    val detail =
        pool.country?.let { code -> "Только " + (Status(countryCode = code).country ?: code) }
            ?: (pool.name + " · " + allowed.size)
    return RouteLabel(title, detail, group.icon(false, proxy), if (proxy) Amber else Sky)
}

/** Выделить остановку одновременно текстом, символом и цветом. */
internal fun interrupted(reason: String, limited: Boolean = false) =
    RouteLabel(
        "Остановлено",
        reason,
        R.drawable.ic_warn,
        if (limited) Rose else Amber,
        failed = true,
    )
