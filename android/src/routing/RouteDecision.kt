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
 */
internal data class RouteDecision(
    val selected: String,
    val reason: String,
    val alternatives: List<String> = emptyList(),
    val pending: Boolean = false,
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
 */
internal fun SessionPlan.choose(
    route: ExitRoute,
    latency: Map<String, Int>?,
    previous: String?,
    blocked: Set<String>,
    now: Long,
    countries: Map<String, String?>? = null,
): RouteDecision {
    val g = groups.single { it.id == route.id }
    if (g.paused)
        return RouteDecision(ExitRoute.BLOCK, "Назначение приостановлено. Выберите замену.")
    if (route.directOnly)
        return RouteDecision(
            ExitRoute.DIRECT,
            if (g.alwaysDirect) "Приложение всегда использует обычную сеть."
            else "Сайт увидит IP обычной сети.",
        )
    if (route.servers.isEmpty())
        return RouteDecision(
            ExitRoute.BLOCK,
            "Нет выбранных серверов. Проверьте подключение и закреплённую страну.",
        )
    val pinned = if (g.target == "pool") settings.pools.find { it.id == g.ref }?.country else null
    fun matches(id: String) = pinned == null || countries == null || countries[id] == pinned
    fun live(id: String) = latency == null || (latency[id] ?: 0) > 0 && matches(id)
    val primary = route.servers.filterNot { g.failure == "backup" && it == g.backup }
    if (previous in blocked || primary.isNotEmpty() && primary.all { it in blocked })
        return RouteDecision(
            ExitRoute.BLOCK,
            "Исчерпан лимит подключения. Резерв по отказу не применяется.",
        )
    val permitted = primary.filter { it !in blocked && !expired(it, now) }
    val available = permitted.filter(::live).sortedBy { latency?.get(it) ?: 0 }
    if (previous != null && previous in primary) {
        if (previous in available)
            return RouteDecision(previous, "Сохраняем работающий сервер.", available - previous)
        if (g.failure == "immediate") {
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
    if (pinned != null && permitted.any { !matches(it) })
        return RouteDecision(
            ExitRoute.BLOCK,
            "Закреплённая страна не подтверждена. Проверьте выход или измените закрепление.",
        )
    val backup = g.backup
    if (
        g.failure == "backup" &&
            backup != null &&
            backup in route.servers &&
            backup !in blocked &&
            !expired(backup, now)
    ) {
        if (live(backup))
            return RouteDecision(
                backup,
                "Используется выбранный резерв. Основной выход недоступен.",
            )
        if (latency != null && backup !in latency)
            return RouteDecision(ExitRoute.BLOCK, "Проверяем резервный сервер.", pending = true)
    }
    if (route.allowDirect && g.failure == "direct")
        return RouteDecision(ExitRoute.DIRECT, "Вы разрешили прямой резерв. Сайт видит обычный IP.")
    return RouteDecision(
        ExitRoute.BLOCK,
        if (permitted.isEmpty() && primary.any { expired(it, now) })
            "Срок доступа истёк. Обновите подписку."
        else "Нет доступных разрешённых серверов. Передача остановлена.",
    )
}
