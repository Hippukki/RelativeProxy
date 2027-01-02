// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate
import java.time.format.DateTimeFormatter

/** Указать срок остановки пакета только при подтверждённом исчерпании, отдельно от ошибок учёта. */
internal fun ClientSettings.stopReason(decision: RouteDecision): String {
    val profile = decision.limitedProfile ?: return decision.reason
    val limit = limits.find { it.profile == profile } ?: return decision.reason
    val name = connections.find { it.id == profile }?.name ?: return decision.reason
    if (decision.accountingUnavailable) return "$name · ${decision.reason}"
    val date =
        TrafficDates.nextPeriod(LocalDate.now(), limit.day)
            .format(DateTimeFormatter.ofPattern("dd.MM.yyyy"))
    return "$name · лимит исчерпан. Новый период с $date."
}

/** Показать подключение с поставщиком, типом и доступной страной. */
internal fun ClientSettings.display(connection: ConnectionRecord?): String {
    if (connection == null) return "Профиль недоступен"
    val country = connection.country?.let { Status(countryCode = it).country }
    val source = subscriptions.find { it.id == connection.source }?.name ?: "Свой профиль"
    return listOfNotNull(
            connection.name,
            if (connection.server.isProxy) "Прокси" else "VPN",
            source,
            country,
        )
        .joinToString(" · ")
}

/** Назвать выбранное направление, включая приостановку и ограничения по стране. */
internal fun ClientSettings.target(group: RouteGroup): String =
    when {
        group.paused -> "Трафик заблокирован"
        group.alwaysDirect -> "Всегда напрямую"
        group.target == "direct" -> "Напрямую"
        group.target == "profile" -> display(connections.find { it.id == group.ref })
        else ->
            pools.find { it.id == group.ref }?.let(::describePool) ?: "Группа серверов недоступна"
    }

/** Не выдавать удалённые серверы за варианты автоматического выбора. */
internal fun ClientSettings.describePool(pool: ServerPool): String {
    val ids = pool.members.toSet()
    val known = connections.filter { it.id in ids }
    if (pool.pin != null) {
        val pinned = known.find {
            it.id == pool.pin && (pool.country == null || it.country == pool.country)
        }
        return pool.name +
            " · " +
            (pool.country?.let { "Только " + (countryName(it) ?: it) + " · " } ?: "") +
            (pinned?.let { "Закреплён · " + it.name } ?: "Закрепление недоступно · выберите замену")
    }
    val count = known.count { pool.country == null || it.country == pool.country }
    val choice =
        if (pool.country != null)
            "Только " + (Status(countryCode = pool.country).country ?: pool.country)
        else "Автовыбор"
    return pool.name + " · " + choice + if (count == 0) " · нет серверов" else " · " + count
}

/** Объяснить последствия отказа до изменения работающей сессии. */
internal fun ClientSettings.failure(group: RouteGroup): String =
    when {
        group.target == "direct" -> "Только обычная сеть. Сайт видит ваш IP."
        group.failure == "direct" -> "При отказе перейти напрямую. Изменится видимый IP."
        group.failure == "immediate" -> "При обрыве остановить передачу сразу."
        group.failure == "backup" -> {
            val backup = connections.find { it.id == group.backup }
            "Резерв · " +
                display(backup) +
                (if (backup?.server?.isProxy == true) ". Будет расходоваться пакет." else ".")
        }
        else -> "Только выбранные серверы. Если они недоступны, передача остановится."
    }

/** Показать точные адреса и доменные зоны в той же записи, что и в редакторе. */
internal fun RouteMember.label(catalog: ServiceCatalog, installed: Map<String, String>): String =
    when (kind) {
        "service" -> catalog.get(name).name
        "full", "tld" -> "$kind:$name"
        "android" -> installed[name] ?: "$name (не установлено)"
        else -> name
    }

/** Расшифровать состав с понятными названиями установленных приложений. */
internal fun Client.members(group: RouteGroup, catalog: ServiceCatalog) =
    group.items.joinToString { item ->
        if (item.kind == "windows") item.name + " (нужно сопоставить)"
        else item.label(catalog, installed)
    }
