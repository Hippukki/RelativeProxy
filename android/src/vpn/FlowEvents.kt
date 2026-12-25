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
        if (tag.startsWith("via-")) group = tag.removePrefix("via-")
    }
    val exit =
        when {
            outbound == "direct" -> "direct"
            outbound.startsWith("out-") -> outbound.removePrefix("out-")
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
        val e = entries.next()
        val key = e.getID()
        ids?.add(key)
        val c = e.connection
        record(
            key,
            c?.flow(),
            c?.uplinkTotal ?: e.uplinkDelta,
            c?.downlinkTotal ?: e.downlinkDelta,
            e.type.toLong() == Libbox.ConnectionEventClosed || (c?.closedAt ?: 0) > 0,
        )
    }
    if (ids != null) reset(ids)
}
