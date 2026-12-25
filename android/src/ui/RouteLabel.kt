// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.view.Gravity
import android.view.View
import android.widget.LinearLayout
import android.widget.TextView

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
    val accent: Int,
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
            "active" -> activeId
            "profile" -> group.ref
            "pool" -> pools.find { it.id == group.ref }?.pin
            else -> null
        }
    return connections.find { it.id == profile }
}

/** Получить короткое название направления без ложного обещания типа сервера в смешанном наборе. */
internal fun ClientSettings.ruleLabel(group: RouteGroup): RouteLabel {
    if (group.paused) return interrupted("Выберите замену")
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
        val detail = if (group.target == "active") "Активный · " + profile.name else profile.name
        return RouteLabel(
            if (proxy) "Прокси" else "VPN",
            detail,
            group.icon(false, proxy),
            if (proxy) Amber else Sky,
        )
    }
    if (group.target != "pool") return interrupted("Выберите профиль")
    val pool = pools.find { it.id == group.ref } ?: return interrupted("Нет серверов")
    if (pool.pin != null) return interrupted("Нет закреплённого сервера")
    val selected = pool.members.toSet()
    val allowed =
        connections.filter {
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

/**
 * Разместить группу и выход в двух колонках или друг под другом при крупном шрифте. Полный текст
 * остаётся доступен при открытии строки.
 *
 * @return Поле с текущим расходом группы или активным назначением.
 */
internal fun Main.routeLine(
    parent: LinearLayout,
    group: RouteGroup,
    members: String,
    output: RouteLabel,
    click: () -> Unit,
): TextView {
    val row = parent.listRow(click = click)
    row.setPadding(dp(12), dp(8), dp(9), dp(8))
    row.tile(output.icon, output.accent)
    val columns = row.add(if (largeText) column() else row(), 0, left = 9, weight = 1f)
    val labels =
        columns.add(column(), if (largeText) Full else 0, weight = if (largeText) 0f else 1f)
    val maxTitle = if (largeText) 3 else if (group.id == ExitRoute.DEFAULT) 2 else 1
    labels.add(label(group.name, 14, Text, true).limitLines(maxTitle))
    labels.add(label(members, 12, Soft).limitLines(if (largeText) 3 else 1), top = 2)
    val usage = labels.add(label("", 11, Soft), top = 2)
    usage.visibility = View.GONE

    val right =
        columns.add(
            column(),
            if (largeText) Full else 0,
            left = if (largeText) 0 else 6,
            top = if (largeText) 7 else 0,
            weight = if (largeText) 0f else 1.12f,
        )
    val align = if (largeText) Gravity.START else Gravity.END
    val accent = if (output.failed) output.accent else Text
    right.add(label(output.title, 15, accent, true).apply { gravity = align }.limitLines(2))
    right.add(label(output.detail, 12, Soft).apply { gravity = align }.limitLines(2), top = 2)
    output.latency?.let { delay ->
        right.gravity = align
        right.add(label("$delay мс", 11, Mint).icon(R.drawable.ic_signal, Mint, 13), Auto, top = 2)
    }
    row.add(symbol(R.drawable.ic_chev, Hint), dp(13), dp(13), left = 3)
    return usage
}
