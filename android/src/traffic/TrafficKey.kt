// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Признаки независимого среза дневной статистики без доменов и URL.
 *
 * @property direction Направление фактического соединения.
 * @property profile Выбранный сервер либо обычная сеть.
 * @property group Ключ группы или служебной категории.
 * @property label Имя группы на момент передачи.
 * @property service Однозначно распознанный набор при наличии.
 * @property app Приложение при наличии данных.
 */
internal data class TrafficKey(
    val direction: String,
    val profile: String,
    val group: String,
    val label: String,
    val service: String?,
    val app: String?,
) {
    init {
        checkId(profile)
        checkId(group)
        require(direction in setOf("direct", "proxy", "vpn"))
    }

    companion object {
        /** Отнести байты к фактическому серверу, даже если правила позже изменились. */
        fun classify(plan: SessionPlan, flow: TrafficFlow): TrafficKey {
            val profile = requireNotNull(flow.exit)
            val direction =
                when {
                    profile == ExitRoute.DIRECT -> "direct"
                    plan.servers.getValue(profile).isProxy -> "proxy"
                    else -> "vpn"
                }
            if (flow.service)
                return TrafficKey(direction, profile, "internal", "Служебный трафик", null, null)
            val group = plan.groups.find { it.id == flow.group }
            if (
                group == null ||
                    group.id == ExitRoute.DEFAULT && flow.domain == null && flow.app == null
            )
                return TrafficKey(direction, profile, "unknown", "Не распознано", null, flow.app)
            val match = plan.index.match(flow.app, flow.domain)
            val service =
                if (match.group.id == group.id) match.services.singleOrNull()?.name else null
            return TrafficKey(direction, profile, group.id, group.name, service, flow.app)
        }
    }
}
