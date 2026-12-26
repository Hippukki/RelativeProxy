// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.File
import org.json.JSONArray

/** Проверить единый набор сценариев маршрутизации, включая банк и ручной приоритет. */
internal fun checkGroups() {
    val data = groupSample()
    val plan = SessionPlan(data)
    checkCatalog(data)
    checkSeparateTwitch(releasePlan(data))
    checkProbeSchedule(data)
    checkRoutePriority(plan)
    checkExitRecovery(plan)
    checkCapRecovery(data)
    checkConfirmedStop(data)
    checkPinnedCountry(data)
    checkReplacedServers(data)
    checkCatalogConflicts(plan)
    checkTrackedConnections()
    println("Group priorities, conflict resolution, catalog changes, failure and recovery passed")
}

/** Исключить перенос измерения на новый адрес или изменившуюся учётную запись с тем же ключом. */
private fun checkReplacedServers(data: ClientSettings) {
    val profile = data.activeProfile ?: error("Expected a manual profile")
    val original = data.connections.last()
    val favorite = original.copy(name = "Работа", favorite = true)
    val renamed = data.copy(connections = data.connections.dropLast(1) + favorite)
    check(data.replacedServers(renamed).isEmpty())
    val changed = data.withProfile(data.active, profile.copy(host = "changed.example"))
    check(data.replacedServers(changed) == setOf(original.id))
    val rotated = data.withProfile(data.active, profile.copy(password = "another-fixture"))
    check(data.replacedServers(rotated) == setOf(original.id))
    val removed = data.copy(connections = data.connections.dropLast(1))
    check(data.replacedServers(removed) == setOf(original.id))
}

/** Создать независимые маршруты с общим набором серверов для двух видеосервисов. */
private fun groupSample(): ClientSettings {
    val parsed = SubscriptionParser.parse(File("../../shared/tests/subscription.txt").readText())
    val choices =
        parsed.items.take(2).mapIndexed { index, item ->
            ConnectionRecord(
                item.name,
                requireNotNull(item.server),
                if (index == 0) "a" else "b",
                country = item.country,
            )
        } +
            ConnectionRecord(
                "Рабочий",
                ServerSpec("https", "proxy.example", 443, "demo", "demo"),
                "paid",
                slot = 1,
            )
    val pool = ServerPool("Европа", listOf("a", "b"), "europe")
    val video =
        RouteGroup(
            "Видео",
            listOf(
                RouteMember("service", "youtube"),
                RouteMember("service", "twitch"),
                RouteMember("android", "example.player"),
            ),
            "video",
            "pool",
            "europe",
        )
    val work =
        RouteGroup(
            "Работа",
            listOf(
                RouteMember("service", "chatgpt"),
                RouteMember("service", "codex"),
                RouteMember("domain", "private.files.youtube.com"),
            ),
            "work",
            "profile",
            "paid",
        )
    val bank =
        RouteGroup(
            "Банк",
            listOf(RouteMember("android", "example.bank")),
            "bank",
            "direct",
            alwaysDirect = true,
        )
    val special =
        RouteGroup(
            "Исключение",
            listOf(RouteMember("domain", "files.youtube.com")),
            "exception",
            "direct",
        )
    return ClientSettings(
        activeId = "paid",
        connections = choices,
        pools = listOf(pool),
        groups = listOf(video, work, bank, special),
        catalog = File("../../shared/tests/catalog-v1.json").readText(),
        rest = RouteGroup.rest(false),
    )
}

/** Подготовить конфигурацию стенда для прямого чата и рабочего прокси. */
private fun checkSeparateTwitch(data: ClientSettings) {
    val (video, work, bank, special) = data.groups
    val splitVideo = video.copy(items = video.items.filterNot { it.name == "twitch" })
    val live =
        RouteGroup(
            "Эфир",
            listOf(
                RouteMember("service", "twitch"),
                RouteMember("domain", "edge.test"),
                RouteMember("domain", "delivery.test"),
            ),
            "live",
            "direct",
        )
    val sites = SessionPlan(data.copy(groups = listOf(splitVideo, work, bank, special, live)))
    File("config-sites.json").writeText(managedConfig(sites.servers, sites.routes, ProbePort()))
    check(sites.index.match(null, "irc-ws.chat.twitch.tv").group.id == "live")
    check(sites.index.match(null, "video-weaver.test.ttvnw.net").group.id == "live")
    check(sites.index.match(null, "chatgpt.com").group.id == "work")
}

/** Проверить приоритет активных серверов, повторные пробы и сброс при смене сети. */
private fun checkProbeSchedule(data: ClientSettings) {
    val choices = data.connections
    val pool = data.pools.single()
    val additional =
        (0 until 512).map { index ->
            ConnectionRecord("Узел " + index, choices.first().server, "alternative-" + index)
        }
    val many =
        data.copy(
            connections = choices + additional,
            pools = listOf(pool.copy(members = pool.members + additional.map { it.id })),
        )
    val schedule = ProbeSchedule(SessionPlan(many))
    val active = listOf("a", "paid", ExitRoute.DIRECT)
    val first = schedule.take(100, 4, emptyList(), { true }, { false })
    check(first.containsAll(active))
    first.forEach { schedule.complete(it, it != "paid", 100) }
    val retry = schedule.take(109, 2, active, { true }, { false })
    check("paid" in retry && "a" !in retry)
    val closed = schedule.take(121, 4, active, { it != "paid" }, { it == "b" })
    check("a" in closed && "paid" !in closed && "b" !in closed)
    schedule.clear()
    check(schedule.take(122, 4, active, { true }, { false }).containsAll(active))
}

/** Сравнить решения с общей таблицей адресов Android и Windows. */
private fun checkRoutePriority(plan: SessionPlan) {
    val samples = JSONArray(File("../../shared/tests/routes.json").readText())
    for (index in 0 until samples.length()) {
        val sample = samples.getJSONObject(index)
        val match = plan.index.match(sample.nullableText("android"), sample.nullableText("domain"))
        check(match.group.id == sample.str("group")) { "Rule $index" }
    }
    check(plan.index.match(null, "chatgpt.com").services.size == 2)
}

/** Различить остановку, переключение на разрешённый выход, резерв и восстановление. */
private fun checkExitRecovery(plan: SessionPlan) {
    val data = plan.settings
    val video = data.groups.first()
    val stream = plan.routes.first()
    val paid = plan.routes[1]
    check(stream.servers == listOf("a", "b") && !stream.allowDirect)
    val strict = SessionPlan(data.copy(groups = listOf(video.copy(failure = "immediate"))))
    check(strict.choose(strict.routes.first(), emptyMap(), "a", emptySet(), 0).pending)
    check(!strict.choose(strict.routes.first(), mapOf("a" to 0), "a", emptySet(), 0).pending)
    val latency = mutableMapOf("a" to 42, "b" to 50, "paid" to 16)
    check(plan.choose(stream, latency, null, emptySet(), 0).selected == "a")
    latency["b"] = 41
    check(plan.choose(stream, latency, "a", emptySet(), 0).selected == "a")
    latency["a"] = 0
    check(plan.choose(stream, latency, "a", emptySet(), 0).selected == "b")
    latency["b"] = 0
    check(plan.choose(stream, latency, "b", emptySet(), 0).selected == "stopped")
    check(plan.choose(paid, latency, "paid", emptySet(), 0).selected == "paid")
    val backup =
        SessionPlan(data.copy(groups = listOf(video.copy(failure = "backup", backup = "paid"))))
    checkBackupPriority(backup)
    check(backup.choose(backup.routes.first(), latency, "a", emptySet(), 0).selected == "paid")
    check(
        backup.choose(backup.routes.first(), latency, "paid", setOf("paid"), 0).selected ==
            "stopped"
    )
    latency["a"] = 28
    latency["paid"] = 0
    check(plan.choose(paid, latency, "paid", emptySet(), 0).selected == "stopped")
    check(plan.choose(stream, latency, "b", emptySet(), 0).selected == "a")
}

/** Сохранить остановку платного выхода при восстановлении основного VPN и независимость банка. */
private fun checkCapRecovery(data: ClientSettings) {
    val video = data.groups.first().copy(failure = "backup", backup = "paid")
    val draft = data.copy(groups = listOf(video) + data.groups.drop(1))
    val plan = SessionPlan(draft)
    val blocked = setOf("paid")
    val latency = mutableMapOf("a" to 0, "b" to 0)
    val stopped = plan.choose(plan.routes.first(), latency, "paid", blocked, 0)
    check(stopped.selected == ExitRoute.BLOCK && stopped.limitedProfile == "paid")
    check(stopped.withAccounting(blocked).accountingUnavailable && !stopped.accountingUnavailable)
    latency["a"] = 42
    check(plan.choose(plan.routes.first(), latency, "paid", blocked, 0).selected == "a")
    check(plan.choose(plan.routes[1], latency, "paid", blocked, 0).selected == ExitRoute.BLOCK)
    check(
        plan.choose(plan.routes[2], latency, ExitRoute.DIRECT, blocked, 0).selected ==
            ExitRoute.DIRECT
    )
    val direct =
        SessionPlan(data.copy(groups = listOf(video.copy(failure = "direct", backup = null))))
    val failed = mapOf("a" to 0, "b" to 0, "paid" to 8)
    for (policy in listOf(plan, direct)) {
        check(
            policy.choose(policy.routes.first(), failed, "a", setOf("a"), 0).selected ==
                ExitRoute.BLOCK
        )
    }
}

/**
 * Проверка действующего маршрута должна показывать решение контроллера и ждать его при смене
 * ревизии.
 */
private fun checkConfirmedStop(data: ClientSettings) {
    val strict =
        data.copy(
            groups = listOf(data.groups.first().copy(failure = "immediate")) + data.groups.drop(1)
        )
    val plan = SessionPlan(strict)
    val route = plan.routes.first()
    for (delay in listOf(42, 0, 42)) {
        val readings = mapOf("a" to delay, "b" to 12, "paid" to 9)
        val choice = plan.choose(route, readings, "a", emptySet(), 0)
        val state =
            Status(
                running = true,
                decisions = mapOf(route.id to choice),
                revision = strict.revision,
            )
        check(choice.selected == if (delay == 0) ExitRoute.BLOCK else "a")
        check(state.decisionFor(strict, route.id) == choice)
        check(state.copy(decisions = emptyMap()).decisionFor(strict, route.id) == null)
        check(state.decisionFor(strict.copy(revision = "other"), route.id) == null)
        check(plan.choose(plan.routes[1], readings, "paid", emptySet(), 0).selected == "paid")
        check(
            plan.choose(plan.routes[2], readings, ExitRoute.DIRECT, emptySet(), 0).selected ==
                ExitRoute.DIRECT
        )
    }
}

/** Не принимать сервер с отличающейся фактической страной выхода. */
private fun checkPinnedCountry(data: ClientSettings) {
    val pool = data.pools.single()
    val pinned = SessionPlan(data.copy(pools = listOf(pool.copy(country = "FI"))))
    check(pinned.routes.first().servers == listOf("b"))
    check(
        pinned
            .choose(
                pinned.routes.first(),
                mapOf("b" to 20),
                null,
                emptySet(),
                0,
                mapOf("b" to "SE"),
            )
            .selected == "stopped"
    )
}

/** Разрешить общее условие и проверить изменение каталога до записи. */
private fun checkCatalogConflicts(plan: SessionPlan) {
    val data = plan.settings
    val (video, work, bank, special) = data.groups
    val moved =
        data.copy(
            groups =
                listOf(
                    video,
                    work,
                    bank,
                    special.copy(items = special.items + RouteMember("service", "twitch")),
                )
        )
    val conflict = runCatching { SessionPlan(moved) }.exceptionOrNull() as RuleConflict
    val resolved = SessionPlan(conflict.resolve(moved, special.id))
    check(resolved.index.match(null, "irc-ws.chat.twitch.tv").group == resolved.groups[3])
    check(resolved.index.match(null, "chatgpt.com").group == work)
    val other =
        requireNotNull(data.catalog)
            .replace("\"version\": 1", "\"version\": 2")
            .replace("youtube-nocookie.com", "new.example")
    check(
        "new.example" in
            requireNotNull(
                ServiceCatalog.read(data.catalog).importLocal(ServiceCatalog.read(other))
            ) &&
            CatalogImpact.compare(data, data.copy(catalog = other)).details.any {
                "new.example" in it
            }
    )
    check(SessionPlan(data.copy(catalog = other)).index.match(null, "new.example").group == video)
    check(plan.index.match(null, "new.example").group.id == "default")
    check(plan.estimate("a").contains("0 ГБ") && plan.estimate("paid").contains("около 1 ГБ"))
}

/** Учитывать закрытый поток только один раз после сброса подписки на события. */
private fun checkTrackedConnections() {
    var bytes = 0L
    val tracker = ConnectionTracker { _, up, down -> bytes += up + down }
    /** Создать повторяющееся событие одной передачи. */
    fun sample() = TrafficFlow("video", "b", "r1.googlevideo.com", "example.player", false)
    tracker.record("one", sample(), 0, 0, false)
    tracker.record("one", null, 2, 5, false)
    tracker.record("one", sample(), 4, 100, true)
    tracker.reset(emptySet())
    tracker.record("one", sample(), 4, 100, true)
    tracker.record("two", sample(), 4, 100, true)
    check(bytes == 208L && tracker.last("r1.googlevideo.com", null)?.exit == "b")
}

/** Убедиться, что платный резерв не опережает первичные проверки и не обходит лимит. */
private fun checkBackupPriority(plan: SessionPlan) {
    val route = plan.routes.first()
    val partial = mutableMapOf("a" to 0, "paid" to 3)
    check(plan.choose(route, partial, null, emptySet(), 0).pending)
    partial["b"] = 75
    check(plan.choose(route, partial, "paid", emptySet(), 0).selected == "b")
    partial.remove("paid")
    partial["b"] = 0
    check(plan.choose(route, partial, null, emptySet(), 0).pending)
    partial["paid"] = 3
    check(plan.choose(route, partial, null, setOf("a", "b"), 0).selected == ExitRoute.BLOCK)
}
