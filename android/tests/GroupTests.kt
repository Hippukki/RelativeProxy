// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.File
import kotlin.math.hypot
import org.json.JSONArray

/** Проверить единый набор сценариев маршрутизации, включая банк и ручной приоритет. */
internal fun checkGroups() {
    val data = groupSample()
    val plan = SessionPlan(data)
    checkGroupAppearance(data)
    checkExplicitRoutes(data)
    checkCatalog(data)
    checkGlobe(plan)
    checkSeparateTwitch(releasePlan(data))
    checkProbeSchedule(data)
    checkRoutePriority(plan)
    checkExitRecovery(plan)
    checkCapRecovery(data)
    checkConfirmedStop(data)
    checkSavedConditions(plan)
    checkPinnedCountry(data)
    checkGroupSelection(data)
    checkDestination(data)
    checkReplacedServers(data)
    checkCatalogConflicts(plan)
    checkTrackedConnections()
    println("Group priorities, conflict resolution, catalog changes, failure and recovery passed")
}

/** Название, состав и ручные настройки дают тот же результат, что и на ПК. */
private fun checkGroupAppearance(data: ClientSettings) {
    val json = File("../../desktop/extension/appearance/group-styles.json").readText()
    val styles = GroupStyles(org.json.JSONObject(json))
    fun icon(name: String, vararg items: String) =
        styles.automatic(name, items.asSequence(), false).icon.id
    check(icon("Запрещённые соцсети", "telegram", "instagram") == "users")
    check(icon("Нейросети", "youtube") == "sparkles")
    check(icon("Дома", "chatgpt", "codex.exe", "youtube") == "sparkles")
    check(icon("mailbox", "telegram", "instagram") == "layers")
    check(icon("", "www.youtube.com") == "circle-play")
    check(icon("", "notyoutube.com") == "layers")
    check(styles.resolve(data.rest).icon.id == "globe")
    val group = data.groups.first().copy(name = "Видео", groupIcon = "rocket", groupColor = "mint")
    val restored = RouteGroup.read(group.json())
    check(restored == group && styles.resolve(restored).icon.id == "rocket")
    check(styles.resolve(group.copy(groupIcon = "future-icon")).icon.id == "circle-play")
    check(styles.resolve(group.copy(groupColor = null)).color.id == "red")
    check(styles.resolve(group.copy(target = "direct", ref = null)) == styles.resolve(group))
    check(!data.rest.json().has("groupIcon") && !data.rest.json().has("groupColor"))
    val legacy = data.copy(single = true, rest = data.rest.copy(groupColor = "mint"))
    val migrated = legacy.bindSavedRoutes()
    check(!migrated.single && migrated.rest.groupColor == "mint")
}

/** У выбранного подключения и резерва независимые ключи. Прямой выход не наследует резерв. */
private fun checkDestination(data: ClientSettings) {
    val video = data.groups.first()
    val editor = RouteDestination(data, video, null)
    check(editor.reference() == "europe")
    check(editor.reserveOptions().map { it.id } == listOf("paid"))
    editor.failure = "backup"
    editor.reserve.id = "paid"
    check(editor.backup() == "paid")
    editor.selectPool(data.pools.single().copy(country = "DE"))
    check(editor.reserveOptions().isEmpty())
    check(runCatching { editor.backup() }.exceptionOrNull() is DisplayIssue)
    editor.mode = "profile"
    editor.primary.id = "paid"
    check(runCatching { editor.backup() }.exceptionOrNull() is DisplayIssue)
    editor.primary.selectSource("new")
    check(editor.primary.id == null)
    editor.mode = "direct"
    check(editor.reference() == null && editor.backup() == null)
    check(data.pools.single().country == null)
}

/** Один прокси и два сервера подписки могут работать вместе с прямым общим маршрутом. */
private fun checkExplicitRoutes(data: ClientSettings) {
    val (video, work, bank) = data.groups
    val social = RouteGroup(
        "Общение",
        listOf(RouteMember("domain", "social.test")),
        target = "profile",
        ref = "b",
    )
    val legacy = data.copy(
        groups = listOf(
            video.copy(target = "profile", ref = "a"),
            work.copy(target = "active", ref = null),
            bank,
            social,
        )
    )
    val bound = legacy.bindSavedRoutes()
    check(bound.bindSavedRoutes() == bound && bound.activeId == null && bound.needsTunnel)
    val plan = SessionPlan(bound)
    fun route(host: String) = plan.routes.single { it.id == plan.index.match(null, host).group.id }
    check(route("chatgpt.com").servers == listOf("paid"))
    check(route("youtube.com").servers == listOf("a") && route("social.test").servers == listOf("b"))
    check(route("other.test").allowDirect && route("other.test").servers.isEmpty())
    val single = legacy.copy(single = true).bindSavedRoutes()
    check(single.rest.ref == "paid" && !single.single && single.activeId == null)
    check(single.groups.filterNot { it.alwaysDirect }.all { it.disabled })
    check(SessionPlan(single).groups.map { it.id }.toSet() == setOf(bank.id, ExitRoute.DEFAULT))
    check(ClientSettings.read(org.json.JSONObject(single.json().toString())) == single)
    val missing = legacy.copy(activeId = "gone").bindSavedRoutes()
    val stopped = SessionPlan(missing).routes.single { it.id == work.id }
    check(stopped.servers.isEmpty() && !stopped.allowDirect)
}

/** Ручной выбор отделяет только одну группу и соблюдает правила отказа и доступности. */
private fun checkGroupSelection(data: ClientSettings) {
    val (video, work, bank) = data.groups
    val pool = data.pools.single()
    val both = data.copy(groups = listOf(video, work.copy(target = "pool", ref = pool.id), bank))
    val changed = both.selectGroupServer(video.id, "b")
    val first = changed.groups.first()
    check(changed.groups.drop(1) == both.groups.drop(1))
    check(changed.pools.first() == pool && changed.pools.last().pin == "b" && first.ref != pool.id)
    check(SessionPlan(changed).routes.first().servers == listOf("b"))
    check(changed.selectGroupServer(video.id, "b") == changed)
    val auto = changed.selectGroupServer(video.id, null)
    check(auto.pools.size == 2 && auto.pools.last().pin == null)
    check(SessionPlan(auto).routes.first().servers == pool.members)
    check(ClientSettings.read(changed.json()) == changed)
    val manual = data.selectGroupServer(work.id, "a")
    check(manual.groups[1] == work.copy(ref = "a") && manual.pools == data.pools)
    val narrowed =
        data.copy(
            connections =
                data.connections.map { it.copy(country = if (it.id == "a") "DE" else "FI") },
            pools = listOf(pool.copy(country = "DE")),
        )
    val fixed = narrowed.selectGroupServer(video.id, "a")
    check(SessionPlan(fixed).poolFor(fixed.groups.first())?.country == "DE")
    check(fixed.pools.size == narrowed.pools.size)
    check(fixed.pools.single().pin == "a")
    val reopened = ClientSettings.read(fixed.json())
    check(reopened == fixed && reopened.selectGroupServer(video.id, null) == narrowed)
    val legacy = fixed.pools.single().json().apply { remove("autoMembers") }
    val restricted = ServerPool.read(legacy)
    check(restricted.members == listOf("a") && restricted.country == "DE" && restricted.pin == null)
    val alternate =
        both.copy(
            connections = both.connections.map { it.copy(country = "DE") },
            pools = narrowed.pools,
        )
    val one = alternate.selectGroupServer(video.id, "a")
    val two = ClientSettings.read(one.json()).selectGroupServer(video.id, "b")
    check(two.pools.size == 2 && two.pools.first() == alternate.pools.single())
    check(
        two.groups[1] == alternate.groups[1] &&
            SessionPlan(two).routes.first().servers == listOf("b")
    )
    val automatic = two.selectGroupServer(video.id, null)
    check(SessionPlan(automatic).routes.first().servers == listOf("a", "b"))
    val changedCountry = two.copy(connections = narrowed.connections)
    check(SessionPlan(changedCountry).routes.first().servers.isEmpty())
    check(changedCountry.planned(changedCountry.groups.first()) == null)
    val current = SessionPlan(two)
    val moved =
        current.choose(
            current.routes.first(),
            mapOf("b" to 10),
            null,
            emptySet(),
            1,
            mapOf("b" to "FI"),
        )
    check(moved.selected == ExitRoute.BLOCK)
    val invalid = one.pools.last().json().put("autoMembers", JSONArray(listOf("b")))
    check(runCatching { ServerPool.read(invalid) }.isFailure)
    val expired =
        data.copy(
            subscriptions = listOf(SubscriptionRecord("Нет доступа", null, "gone", expires = 1)),
            connections =
                data.connections.map { if (it.id == "a") it.copy(source = "gone") else it },
        )
    val backup = data.copy(groups = listOf(work.copy(failure = "backup", backup = "a")))
    fun rejected(settings: ClientSettings, id: String, server: String?) {
        check(
            runCatching { settings.selectGroupServer(id, server) }.exceptionOrNull() is DisplayIssue
        )
    }
    rejected(narrowed, video.id, "b")
    rejected(data, video.id, "paid")
    rejected(data, bank.id, "a")
    rejected(data.copy(single = true), work.id, "a")
    rejected(expired, work.id, "a")
    rejected(backup, work.id, "a")
    rejected(data, work.id, null)
}

/** Смена групп и системного VPN не должна оставлять метки старых проверок и прямого выхода. */
private fun checkGlobe(plan: SessionPlan) {
    val globe = File("../../shared/art/globe.txt").bufferedReader().use { Globe(it) }
    val selections =
        mapOf(
            "video" to RouteDecision("a", "Видео"),
            "work" to RouteDecision("paid", "Работа"),
            "bank" to RouteDecision(ExitRoute.DIRECT, "Банк"),
        )
    val checks =
        mapOf(
            "a" to ExitReading(34, country = "DE"),
            "b" to ExitReading(52, country = "FI"),
            "paid" to ExitReading(71, country = "NL"),
            ExitRoute.DIRECT to ExitReading(12, country = "US"),
        )
    val active =
        Status(
            running = true,
            revision = plan.settings.revision,
            decisions = selections,
            checks = checks,
        )
    val routes = globe.active(plan, active)
    val exits = listOf(Globe.Exit("DE", false), Globe.Exit("NL", true))
    check(routes == Globe.Routes("US", exits))
    check(globe.active(plan, active.copy(running = false)) == Globe.Routes())
    check(globe.active(plan, active.copy(revision = null)) == Globe.Routes())
    val pending = selections + ("video" to RouteDecision("a", "Проверка", pending = true))
    check(globe.active(plan, active.copy(decisions = pending)).exits == exits.drop(1))
    check(globe.active(plan, active.copy(capped = setOf("paid"))).exits == exits.take(1))
    check(globe.active(plan, active.copy(unavailable = setOf("a"))).exits == exits.drop(1))
    val backup = active.copy(decisions = selections + ("video" to RouteDecision("b", "Резерв")))
    check(globe.active(plan, backup).exits.map { it.country } == listOf("FI", "NL"))
    for (reading in listOf(ExitReading(), ExitReading(20, country = "ZZ"))) {
        val changed = active.copy(checks = checks + ("paid" to reading))
        check(globe.active(plan, changed).exits == exits.take(1))
    }

    val mixed = globe.project(routes)
    check(mixed.links.size == 2 && mixed.links[0].start == mixed.links[1].start)
    check(mixed.links[0].end != mixed.links[1].end && mixed.pins.size == 3)
    val unknown = active.copy(checks = checks - ExitRoute.DIRECT)
    val independent = globe.project(globe.active(plan, unknown))
    check(independent.pins.size == 2 && independent.links.isEmpty())
    val shared = globe.project(Globe.Routes("US", listOf(Globe.Exit("NL", false), exits.last())))
    check(shared.pins.size == 2 && shared.links.size == 2)
    check(shared.links[0].at(.5f) != shared.links[1].at(.5f))
    val lower = shared.links.single { it.proxy }.at(.5f)
    val upper = shared.links.single { !it.proxy }.at(.5f)
    check(hypot(lower.x, lower.y) < 1f && hypot(upper.x, upper.y) > hypot(lower.x, lower.y))
    check(shared.links.single { !it.proxy }.points.any { hypot(it.x, it.y) > 1f })
    val split =
        globe.project(Globe.Routes("ES", listOf(Globe.Exit("US", true), Globe.Exit("TR", false))))
    val west = split.links.single { it.proxy }
    val east = split.links.single { !it.proxy }
    check(west.start == east.start && west.end.x < west.start.x && east.end.x > east.start.x)
    check(west.end.y < west.start.y && west.at(.75f).y < west.at(.25f).y)
    check(split.links.all { link -> link.points.any { hypot(it.x, it.y) > 1f } })
    val side = split.fit(420f, 192f)
    check(side.rx > 210f && side.ry < side.rx && side.x < 210f)
    val nearby = globe.project(Globe.Routes("DE", exits.drop(1)))
    check(globe.project(Globe.Routes("NL", exits.drop(1))).links.isEmpty())

    val single = SessionPlan(plan.settings.copy(single = true, groups = emptyList()))
    val one =
        unknown.copy(
            decisions = mapOf(ExitRoute.DEFAULT to selections.getValue("work")),
            originCountry = "ES",
        )
    val proxy = globe.project(globe.active(single, one))
    check(proxy.links.single().proxy && proxy.pins.size == 2)
    check(globe.active(single, one.copy(originCountry = "ZZ")).origin == null)
    val schedule = ProbeSchedule(single)
    check(!schedule.takeOrigin(false) && schedule.takeOrigin(true))
    schedule.clear()
    check(!schedule.takeOrigin(true) && !ProbeSchedule(plan).takeOrigin(true))

    val distant = globe.project(Globe.Routes("AU", listOf(Globe.Exit("BR", true), exits.first())))
    check(distant.pins.size == 3 && distant.links.size == 2)
    val pacific = globe.project(Globe.Routes("US", listOf(Globe.Exit("JP", false))))
    check(pacific.links.size == 1)
    for (frame in
        listOf(
            globe.project(Globe.Routes()),
            mixed,
            independent,
            shared,
            split,
            proxy,
            distant,
            pacific,
            nearby,
        )) {
        check(frame.land.size > 500 && frame.land.all { it.x * it.x + it.y * it.y <= 1.00001f })
        for ((width, height) in listOf(126f to 142f, 94f to 170f, 420f to 192f, 196f to 121f)) {
            val disc = frame.fit(width, height)
            check(disc.y > disc.ry && disc.y - disc.ry < height)
            fun inside(pin: Globe.Pin) =
                disc.x + pin.x * disc.rx in 0f..width && disc.y + pin.y * disc.ry in 0f..height
            check(frame.pins.all(::inside))
            for (link in frame.links) {
                check(link.at(0f) == link.start && link.at(1f) == link.end)
                check(link.points.all(::inside))
                val steps = (0..64).map { link.at(it / 64f) }
                val lengths = steps.zipWithNext { a, b -> hypot(a.x - b.x, a.y - b.y) }
                check(lengths.min() > .95f * lengths.max())
                for (step in 0..128) check(inside(link.at(step / 128f)))
            }
        }
    }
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
    val skipped = SessionPlan(data.copy(groups = listOf(video.copy(disabled = true)) + data.groups.drop(1)))
    check(skipped.index.match(null, "youtube.com").group.id == ExitRoute.DEFAULT)
    check(skipped.index.match(null, "private.files.youtube.com").group.id == "work")
    val blocked = SessionPlan(data.copy(groups = listOf(video.copy(paused = true))))
    val denied = blocked.routes.first { it.id == video.id }
    check(blocked.index.match(null, "youtube.com").group.id == denied.id)
    check(!denied.allowDirect && denied.servers.isEmpty())
    check(blocked.choose(denied, mapOf("a" to 12), null, emptySet(), 0).selected == ExitRoute.BLOCK)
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

/** Перенос условий при прежних ключах не переносит последнее решение сетевого модуля. */
private fun checkSavedConditions(active: SessionPlan) {
    val data = active.settings
    val (video, work, bank, other) = data.groups
    val moved = video.items.last()
    val next =
        SessionPlan(
            data.copy(
                revision = newId(),
                groups =
                    listOf(
                        video.copy(items = video.items - moved),
                        work.copy(items = work.items + moved),
                        bank,
                        other,
                    ),
            )
        )
    check(!active.sameConditions(next, video.id) && !active.sameConditions(next, work.id))
    check(active.sameConditions(next, bank.id) && active.sameConditions(next, other.id))
    val changed = video.copy(items = video.items.reversed(), target = "direct", ref = null)
    val target = SessionPlan(data.copy(groups = listOf(changed, work, bank)))
    check(active.sameConditions(target, video.id))
    check(!active.sameConditions(target, other.id))
    val single = SessionPlan(data.copy(single = true))
    check(active.sameConditions(single, bank.id))
    check(!active.sameConditions(single, video.id) && !single.sameConditions(active, work.id))
    check(!active.sameConditions(single, ExitRoute.DEFAULT))
    val revisedCatalog = requireNotNull(data.catalog).replace("youtu.be", "new.video.test")
    val revised = SessionPlan(data.copy(catalog = revisedCatalog))
    check(!active.sameConditions(revised, video.id) && active.sameConditions(revised, work.id))
    val excluded = SessionPlan(data.copy(excludedApps = listOf("com.google.android.youtube")))
    check(!active.sameConditions(excluded, video.id) && active.sameConditions(excluded, work.id))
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
