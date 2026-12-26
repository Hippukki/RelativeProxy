// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/** Назначения одного снимка с теми же условиями приложений и выходами, что и у ядра. */
internal class CatalogDestinations(settings: ClientSettings) {
    /** Группы сравниваются и для отложенного режима после одного подключения. */
    private val plan = SessionPlan(settings.copy(single = false))

    /** Отдельное исключение Android выводит пакет из VPN ещё до выбора группы. */
    private val excluded = settings.excludedApps.toSet()

    /** Безусловные исключения сохраняют приоритет независимо от домена. */
    val hasDirectOverride = plan.routes.any { it.alwaysDirect }

    /** Включать ли в сравнение отдельную таблицу назначений приложений. */
    var dependsOnApp = false
        private set

    /**
     * Влияние назначения на стоимость и прямой выход.
     *
     * @property id Ключ группы. Отсутствует при потере доменного совпадения.
     * @property text Описание выхода в сводке и подробностях.
     * @property risk Смена назначения может остановить передачу, открыть прямой выход или затронуть
     *   пакет.
     * @property paid Среди разрешённых выходов есть платный профиль.
     */
    data class Destination(
        val id: String?,
        val text: String,
        val risk: Boolean,
        val paid: Boolean = false,
    )

    /** Рассчитываем подпись с учётом закрепления и резерва один раз на группу. */
    private val labels = targets()

    /** Программы с платным выходом попадают в начало краткой сводки. */
    private val applications =
        plan.routes
            .filterNot { it.alwaysDirect }
            .map { route ->
                labels.getValue(route.id) to route.applications.filterNot { it in excluded }
            }
            .filter { (_, names) -> names.isNotEmpty() }
            .sortedWith(
                compareByDescending<Pair<Destination, List<String>>> { it.first.paid }
                    .thenByDescending { it.first.risk }
            )

    /** При потере доменного совпадения решение зависит от распознанного пакета. */
    fun resolve(item: RouteMember): Destination {
        if (item.kind == "android" && item.name in excluded)
            return Destination("outside-vpn", "вне системного VPN", false)
        val group = plan.index.conditionGroup(item)
        if (group != null) return labels.getValue(group.id)
        val fallback = labels.getValue(plan.index.rest.id)
        if (applications.isEmpty()) return fallback.copy(id = null)
        dependsOnApp = true
        return Destination(null, "по правилу приложения, иначе " + fallback.text, true)
    }

    /** Перечисляем варианты один раз для всех адресов без собственного доменного правила. */
    fun programs(compact: Boolean): List<String> = buildList {
        val shown = if (compact) applications.take(2) else applications
        for ((target, names) in shown) {
            val label =
                if (compact && names.size > 1) names.first() + " и ещё " + (names.size - 1)
                else names.joinToString()
            add(label + " → " + target.text)
        }
        if (compact && applications.size > shown.size) add("Другие назначения — в полном списке.")
    }

    /** Выходы уже отобраны планом с учётом ограничений пользователя. */
    private fun targets(): Map<String, Destination> {
        val profiles = plan.settings.connections.associateBy { it.id }
        return plan.routes.associate { route ->
            val group = plan.groupsById.getValue(route.id)
            val title = if (route.id == ExitRoute.DEFAULT) "Остальной трафик" else group.name
            val paid = route.servers.any { plan.servers.getValue(it).isProxy }
            val direction =
                when {
                    route.directOnly -> "напрямую"
                    route.servers.isEmpty() -> "остановлено"
                    else ->
                        buildString {
                            append(
                                plan.poolFor(group)?.name
                                    ?: profiles.getValue(route.servers.first()).name
                            )
                            if (paid) append(" · платный прокси")
                            if (route.allowDirect) append(" · при отказе напрямую")
                        }
                }
            val risk = paid || route.allowDirect || route.servers.isEmpty()
            route.id to Destination(route.id, "$title · $direction", risk, paid)
        }
    }
}
