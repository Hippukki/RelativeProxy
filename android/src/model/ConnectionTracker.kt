// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Счётчики активных потоков и ограниченная история идентификаторов для повторного снимка.
 *
 * @property receive Обработчик ещё не учтённых байтов.
 */
internal class ConnectionTracker(
    private val receive: (TrafficFlow, Long, Long) -> Unit = { _, _, _ -> }
) {
    /** Открытые соединения по внутреннему ключу ядра. */
    private val active = mutableMapOf<String, TrafficFlow>()

    /** Последние закрытые соединения, включая повторные итоговые события. */
    private val closed = linkedSetOf<String>()

    /** Последние наблюдаемые ответы для ручной проверки. */
    private val recent = ArrayDeque<RouteObservation>()

    /** Согласовать открытые соединения с полным снимком ядра. */
    fun reset(ids: Set<String>) {
        active.keys.retainAll(ids)
    }

    /**
     * Принять полные значения при открытии и закрытии или приращение во время передачи.
     *
     * @param id Идентификатор соединения.
     * @param profile Признаки соединения для полного снимка, null для приращения.
     * @param up Отправленные байты.
     * @param down Полученные байты.
     * @param closing Признак завершения соединения.
     */
    fun record(id: String, profile: TrafficFlow?, up: Long, down: Long, closing: Boolean) {
        if (id.isEmpty() || id in closed) return
        val flow = active[id] ?: profile?.also { active[id] = it } ?: return
        val sent = (if (profile == null) up else up - flow.up).coerceAtLeast(0)
        val got = (if (profile == null) down else down - flow.down).coerceAtLeast(0)
        if (
            flow.down == 0L &&
                got > 0 &&
                !flow.service &&
                flow.group != null &&
                flow.exit != null &&
                (flow.domain != null || flow.app != null)
        ) {
            synchronized(recent) {
                if (recent.size == 256) recent.removeFirst()
                recent.addLast(RouteObservation(flow.domain, flow.app, flow.group, flow.exit))
            }
        }
        flow.up += sent
        flow.down += got
        if (flow.exit != null && (sent > 0 || got > 0)) receive(flow, sent, got)
        if (closing) {
            active.remove(id)
            closed.add(id)
            if (closed.size > 2048) closed.remove(closed.first())
        }
    }

    /** Найти ответ только по указанным признакам и только в этом сеансе. */
    fun last(domain: String?, app: String?) =
        synchronized(recent) {
            recent.lastOrNull {
                (domain == null || domain == it.domain) && (app == null || app == it.app)
            }
        }
}
