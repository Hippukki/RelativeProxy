// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import io.nekohasekai.libbox.Connection
import io.nekohasekai.libbox.ConnectionEvents
import io.nekohasekai.libbox.Libbox

/** Подготовить безопасные поля реального соединения, не приписывая общий UID одному приложению. */
private fun Connection.flow(): TrafficFlow {
    val service = inbound != "tun-in"
    val chain = chain()
    var group: String? = null
    while (chain.hasNext()) {
        val tag = chain.next()
        if (tag.startsWith(ExitRoute.ROUTE_PREFIX)) group = tag.removePrefix(ExitRoute.ROUTE_PREFIX)
    }
    val exit =
        when {
            outbound == ExitRoute.DIRECT -> ExitRoute.DIRECT
            outbound.startsWith(ExitRoute.OUTBOUND_PREFIX) ->
                outbound.removePrefix(ExitRoute.OUTBOUND_PREFIX)
            else -> null
        }
    val host =
        if (service) null
        else
            domain
                .orEmpty()
                .ifEmpty { destination.orEmpty().substringBeforeLast(':', "") }
                .takeIf { it.length <= 253 && '/' !in it && ':' !in it }
                ?.let { runCatching { domain(it) }.getOrNull() }
    val names = processInfo?.packageNames()
    val app =
        if (!service && names != null && names.len() == 1 && names.hasNext()) names.next() else null
    return TrafficFlow(group, exit, host, app, service)
}

/** Обработать события libbox, скопировав только разрешённые поля из нативных объектов. */
internal fun ConnectionTracker.consume(batch: ConnectionEvents) {
    val ids = if (batch.reset) mutableSetOf<String>() else null
    val entries = batch.iterator()
    while (entries.hasNext()) {
        val event = entries.next()
        val key = event.getID()
        ids?.add(key)
        val connection = event.connection
        record(
            key,
            connection?.flow(),
            connection?.uplinkTotal ?: event.uplinkDelta,
            connection?.downlinkTotal ?: event.downlinkDelta,
            event.type.toLong() == Libbox.ConnectionEventClosed || (connection?.closedAt ?: 0) > 0,
        )
    }
    if (ids != null) reset(ids)
}
