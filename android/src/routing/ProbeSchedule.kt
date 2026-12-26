// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Расписание сеанса. Большой список видео не задерживает первую проверку остальных групп.
 *
 * @property plan Разрешённые назначения и состав серверов.
 */
internal class ProbeSchedule(private val plan: SessionPlan) {
    /** Срок повторной проверки по фактическому выходу в секундах Unix. */
    private val deadlines = mutableMapOf<String, Long>()

    /** Число приоритетных проверок подряд при наличии ожидающих альтернатив. */
    private var priorityRun = 0

    /** Уникальные выходы, включая прямой только по явному разрешению. */
    val outputs = buildList {
        if (plan.routes.any { it.allowDirect }) add(ExitRoute.DIRECT)
        addAll(plan.servers.keys)
    }

    /** Отдельное измерение нужно только без штатной проверки прямого выхода. */
    private var originPending = ExitRoute.DIRECT !in outputs && plan.servers.isNotEmpty()

    /** Выдать одно разрешение на сеанс после первого подтверждённого подключения. */
    fun takeOrigin(connected: Boolean): Boolean {
        if (!originPending || !connected) return false
        originPending = false
        return true
    }

    /** Проверять проблемные узлы чаще доступных. */
    fun complete(id: String, available: Boolean, now: Long) {
        deadlines[id] = now + if (available) 20 else 8
    }

    /** Обязательно перепроверить выход после восстановления лимита. */
    fun forget(id: String) {
        deadlines.remove(id)
    }

    /** Смена сети требует новых измерений. */
    fun clear() {
        deadlines.clear()
        priorityRun = 0
    }

    /** Дать приоритет активным выходам и первому разрешённому кандидату каждой группы. */
    fun take(
        now: Long,
        capacity: Int,
        active: Collection<String>,
        permitted: (String) -> Boolean,
        running: (String) -> Boolean,
    ): List<String> {
        if (capacity <= 0) return emptyList()
        val due =
            outputs
                .filter { id ->
                    val time = deadlines[id] ?: 0L
                    (time <= now || time > now + 20) && permitted(id) && !running(id)
                }
                .sortedBy { deadlines[it] ?: 0L }
        if (due.isEmpty()) return emptyList()

        val priority = active.toMutableSet()
        priority.add(ExitRoute.DIRECT)
        for (route in plan.routes) route.servers.firstOrNull(permitted)?.let(priority::add)
        val primary = ArrayDeque(due.filter { it in priority })
        val secondary = ArrayDeque(due.filterNot { it in priority })
        return buildList {
            repeat(minOf(capacity, due.size)) {
                if (primary.isEmpty() || priorityRun >= 3 && secondary.isNotEmpty()) {
                    priorityRun = 0
                    add(secondary.removeFirst())
                } else {
                    priorityRun = if (secondary.isEmpty()) 0 else priorityRun + 1
                    add(primary.removeFirst())
                }
            }
        }
    }
}
