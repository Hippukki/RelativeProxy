// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Итог назначения группы без повторной попытки через общее правило.
 *
 * @property selected Идентификатор выхода либо явная остановка.
 * @property reason Пояснение выбора.
 * @property alternatives Остальные разрешённые доступные серверы.
 * @property pending Признак ожидания первой проверки перед выбором резерва.
 * @property limitedProfile Ключ профиля, из-за которого остановлена передача.
 * @property accountingUnavailable Остановка из-за недоступного архива.
 */
internal data class RouteDecision(
    val selected: String,
    val reason: String,
    val alternatives: List<String> = emptyList(),
    val pending: Boolean = false,
    val limitedProfile: String? = null,
    val accountingUnavailable: Boolean = false,
) {
    /** Уточнить причину остановки по тому же снимку учёта, который использовал контроллер. */
    fun withAccounting(unavailable: Set<String>): RouteDecision =
        if (limitedProfile in unavailable)
            copy(
                reason =
                    "Учёт недоступен. Проверьте свободное место и доступ к архиву, затем переподключите VPN.",
                accountingUnavailable = true,
            )
        else this
}

/** Построить прогноз без замеров, сохранив причину запрета из того же снимка архива. */
internal fun SessionPlan.forecast(
    route: ExitRoute,
    restrictions: TrafficRestrictions,
    now: Long,
): RouteDecision =
    choose(route, null, null, restrictions.closed, now).withAccounting(restrictions.unavailable)

/** Указать конкретный пакет, не подменяя исчерпание обычным отказом сервера. */
private fun limitReached(profile: String) =
    RouteDecision(
        ExitRoute.BLOCK,
        "Исчерпан лимит подключения. Резерв по отказу не применяется.",
        limitedProfile = profile,
    )

/**
 * Разрешить выход по состоянию группы, при отсутствии измерений вернуть прогноз.
 *
 * @param route Скомпилированный маршрут.
 * @param latency Задержка в миллисекундах. Ноль означает ошибку, null у карты означает прогноз.
 * @param previous Последний работающий сервер.
 * @param blocked Профили, остановленные по лимиту.
 * @param now Время проверки в секундах Unix.
 * @param countries Фактические страны выходов при наличии результатов.
 * @return Разрешённый выход или явная остановка с пояснением.
 */
internal fun SessionPlan.choose(
    route: ExitRoute,
    latency: Map<String, Int>?,
    previous: String?,
    blocked: Set<String>,
    now: Long,
    countries: Map<String, String?>? = null,
): RouteDecision {
    val group = groupsById.getValue(route.id)
    if (group.paused)
        return RouteDecision(ExitRoute.BLOCK, "Трафик заблокирован в настройках маршрута. Резерв не применяется.")
    if (route.directOnly)
        return RouteDecision(
            ExitRoute.DIRECT,
            if (group.alwaysDirect) "Приложение всегда использует обычную сеть."
            else "Сайт увидит IP обычной сети.",
        )
    if (route.servers.isEmpty())
        return RouteDecision(
            ExitRoute.BLOCK,
            "Нет выбранных серверов. Проверьте подключение и закреплённую страну.",
        )
    val pinned = poolFor(group)?.country
    /** Проверить фактическую страну при наличии сетевых измерений. */
    fun matches(id: String) = pinned == null || countries == null || countries[id] == pinned
    /** Для прогноза допустить ещё не измеренные выходы, в сеансе требовать успешную проверку. */
    fun live(id: String) = latency == null || (latency[id] ?: 0) > 0 && matches(id)
    val backup = group.backup.takeIf { group.failure == "backup" }
    val primary = route.servers.filterNot { it == backup }
    // Лимит основного выхода не разрешает обход через резерв. Закрытый резерв
    // не препятствует возврату на подтверждённый основной выход.
    if (previous != null && previous != backup && previous in blocked) return limitReached(previous)
    if (primary.isNotEmpty() && primary.all { it in blocked }) return limitReached(primary.first())
    val permitted = primary.filter { it !in blocked && !expired(it, now) }
    val available = permitted.filter(::live).sortedBy { latency?.get(it) ?: 0 }
    val strict = group.failure == "immediate" && previous in primary
    choosePrimary(previous, strict, permitted, available, latency)?.let {
        return it
    }

    if (pinned != null && permitted.any { !matches(it) })
        return RouteDecision(
            ExitRoute.BLOCK,
            "Закреплённая страна не подтверждена. Проверьте выход или измените закрепление.",
        )
    if (backup != null && backup in route.servers && backup in blocked) return limitReached(backup)
    if (backup != null && backup in route.servers && !expired(backup, now)) {
        if (live(backup))
            return RouteDecision(
                backup,
                "Используется выбранный резерв. Основной выход недоступен.",
            )
        if (latency != null && backup !in latency)
            return RouteDecision(ExitRoute.BLOCK, "Проверяем резервный сервер.", pending = true)
    }
    if (route.allowDirect && group.failure == "direct")
        return RouteDecision(ExitRoute.DIRECT, "Вы разрешили прямой резерв. Сайт видит обычный IP.")
    return RouteDecision(
        ExitRoute.BLOCK,
        if (permitted.isEmpty() && primary.any { expired(it, now) })
            "Срок доступа истёк. Обновите подписку."
        else "Нет доступных разрешённых серверов. Передача остановлена.",
    )
}

/**
 * Сохранить работающий выход и дождаться первичных проб до выбора резерва.
 *
 * @param previous Последний работающий сервер этой группы.
 * @param strict Остановить передачу при отказе ранее выбранного основного сервера.
 * @param permitted Основные серверы с действующим доступом и оставшимся лимитом.
 * @param available Подтверждённые выходы в порядке возрастания задержки.
 * @param latency Измерения в миллисекундах или отсутствие при прогнозе.
 * @return Основное решение или отсутствие, когда можно рассмотреть резерв.
 */
private fun choosePrimary(
    previous: String?,
    strict: Boolean,
    permitted: List<String>,
    available: List<String>,
    latency: Map<String, Int>?,
): RouteDecision? {
    if (previous != null && previous in available)
        return RouteDecision(previous, "Сохраняем работающий сервер.", available - previous)
    if (strict) {
        if (latency != null && previous in permitted && previous !in latency)
            return RouteDecision(
                ExitRoute.BLOCK,
                "Повторно проверяем выбранный сервер.",
                pending = true,
            )
        return RouteDecision(
            ExitRoute.BLOCK,
            "При отказе выбранного сервера задана немедленная остановка.",
        )
    }
    if (available.isNotEmpty()) {
        val reason =
            when {
                permitted.size == 1 -> "Выбран разрешённый сервер."
                latency == null -> "Автовыбор после проверки доступности."
                else -> "Выбран доступный сервер с низкой задержкой."
            }
        return RouteDecision(available.first(), reason, available.drop(1))
    }
    if (latency != null && permitted.any { it !in latency })
        return RouteDecision(ExitRoute.BLOCK, "Проверяем разрешённые серверы.", pending = true)
    return null
}
