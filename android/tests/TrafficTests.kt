// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.LocalDate
import java.util.concurrent.ConcurrentLinkedQueue
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/** Проверить целые байты, локальный разделитель, допустимые день периода и порог. */
private fun checkLimitInput() {
    for (text in listOf("2,4", "2.4")) {
        val limit = TrafficLimit.fromInput("paid", text, "31", "100", false)
        check(limit == TrafficLimit("paid", 2_400_000_000L, 31, 100, false))
    }
    check(TrafficLimit.fromInput("paid", "0.000000001", "1", "1", true).bytes == 1L)
    check(TrafficLimit.fromInput("paid", "1000000", "1", "1", true).bytes == 1_000_000_000_000_000L)
    for (text in
        listOf(
            "0",
            "1.0000000001",
            "1000000.000000001",
            "1e3",
            "1.2.3",
            "999999999999999999",
            "-1",
            " ",
        )) check(
        runCatching { TrafficLimit.fromInput("paid", text, "1", "80", true) }.exceptionOrNull()
            is DisplayIssue
    )
    check(
        runCatching { TrafficLimit.fromInput("paid", "2", "32", "80", true) }.exceptionOrNull()
            is DisplayIssue
    )
    check(
        runCatching { TrafficLimit.fromInput("paid", "2", "1", "0", true) }.exceptionOrNull()
            is DisplayIssue
    )
}

/** Проверить даты, сохранение истории и лимита после переключений и перезапуска процесса. */
internal fun checkTraffic() {
    checkLimitInput()
    checkDailyOverview()
    checkChartSelection()
    checkGroupHistory()
    checkPeriodSelection()
    val leap = LocalDate.of(2028, 2, 29)
    checkTrafficDates(leap)
    val data = trafficSample()
    checkTrafficBreakdowns(data)
    checkTrafficHistory(data)
    checkLegacyTrafficRules(data)
    checkForecast(data)
    checkTrafficStorage(data, leap)
    checkConcurrentTraffic(data, leap)
    println("Traffic periods, warning, warm and cold limits, recovery and privacy passed")
}

/** Проверить границы фильтров, доли и сортировку до округления, включая записи вне первой тройки. */
private fun checkTrafficBreakdowns(data: ClientSettings) {
    val start = LocalDate.of(2028, 2, 28)
    val days = (0L..2L).map { TrafficDay(start.plusDays(it)) }

    /** Распределить измерения по разным дням и профилям без обращения к архиву. */
    fun add(
        day: Int,
        service: String?,
        down: Long,
        up: Long = 0,
        app: String? = "org.example.browser",
        profile: String = "paid",
        direction: String = "proxy",
    ) {
        val key = TrafficKey(direction, profile, "work", "Старое имя", service, app)
        days[day].rows[key] = TrafficRow(key, up = up, down = down)
    }

    add(0, "Бета", 1_000_000, 2)
    add(0, "Альфа", 1_000_001)
    add(0, "Гамма", 500_000)
    add(2, "Гамма", 499_990, 10)
    add(2, "Дельта", 500_000)
    add(2, null, 499_997, app = null)
    add(2, null, 1_000_000, profile = "old")
    add(2, null, 25, profile = "a", direction = "vpn")
    val names = mapOf("org.example.browser" to "Браузер")
    val view = data.trafficSlice(days, "proxy", "paid", names)
    check(view.overall?.total == 5_000_000L && view.total == Usage(3_999_988, 12))
    check(view.points[1].amount == null && view.points.totals() == view.total)
    check(view.profiles == listOf("paid", "old"))
    val (groups, services, apps) = view.lists
    check(groups.rows.single().key == "work" && groups.rows.single().title == "Работа")
    check(apps.rows.map { it.title } == listOf("Браузер", "Без разбивки"))
    for (list in view.lists) check(list.rows.sumOf { it.amount.total } == 4_000_000L)
    val found = services.matches("  ДЕЛЬ  ", TrafficOrder.NAME).single()
    check(found.title == "Дельта" && found.share == .125 && found.percentage() == "12,5%")
    check(services.matches("Нет совпадения", TrafficOrder.MOST).isEmpty())
    check(services.matches("", TrafficOrder.LEAST).last().title == "Бета")
    check(services.matches("", TrafficOrder.NAME).first().title == "Альфа")
    check(services.rows.take(3).map { it.title } == listOf("Бета", "Альфа", "Гамма"))
    check(services.rows[2].amount == Usage(999_990, 10))
    val empty = data.trafficSlice(days, "direct", null, names)
    check(empty.overall == null && empty.total == null && empty.lists.all { it.rows.isEmpty() })
    val missing = data.trafficSlice(days, "vpn", "b", names)
    check(missing.overall?.total == 25L && missing.profile == "b" && missing.total == null)
    val old = data.trafficSlice(days.take(1), "proxy", "old", names)
    check(old.profile == "old" && old.total == null && old.overall?.total == 2_500_003L)
    check("old" in old.profiles && old.lists.all { it.rows.isEmpty() })
    add(1, null, 0, app = null, direction = "direct")
    val zero = data.trafficSlice(days, "direct", null, names)
    check(zero.total == Usage(0, 0) && zero.lists.first().rows.single().percentage() == "0%")
    check(zero.lists.drop(1).all { it.rows.isEmpty() })
}

/** Смена вкладок использует одни записи. Ошибка старого дня не портит короткий интервал. */
private fun checkTrafficHistory(data: ClientSettings) {
    val today = LocalDate.of(2028, 2, 20)
    val week = today.minusDays(6)
    val since = today.withDayOfMonth(1)
    val limits = listOf(TrafficLimit("paid", 100, 1, 80, true))
    val archive = TrafficArchive({ null }, { _, _ -> })
    val key = TrafficKey("proxy", "paid", "work", "Работа", null, null)
    /** Добавить измерение к архиву, сохранив ранее прочитанный снимок. */
    fun add(date: LocalDate, bytes: Long) {
        val packet = TrafficDay(date)
        packet.rows[key] = TrafficRow(key, down = bytes)
        archive.add(packet)
    }
    add(since, 20)
    add(week, 10)
    add(today, 5)
    val saved = archive.history(today, since, limits)
    add(today, 1)
    val expected = mapOf(today to 5L, week to 15L, since to 35L)
    for (start in listOf(since, week, today, week, since)) {
        val days = saved.periods.getValue(start)
        check(days.last() === saved.periods.getValue(today).single())
        val slice = data.trafficSlice(days, "proxy", "paid", emptyMap())
        check(slice.total?.total == expected.getValue(start))
    }
    check(saved.budgets.getValue("paid").used == 35L)
    check(archive.history(today, since, limits).budgets.getValue("paid").used == 36L)
    val broken =
        TrafficArchive(
            { date ->
                check(date != since)
                null
            },
            { _, _ -> },
        )
    val partial = broken.history(today, since, limits)
    check(partial.periods.keys == setOf(week, today))
    check(partial.budgets.getValue("paid").unavailable)
    check(archive.history(today, today, limits).periods.keys == setOf(week, today))
}

/** Нулевой день, отсутствие замера и сумма за период различимы и после фильтрации. */
private fun checkChartSelection() {
    val start = LocalDate.of(2028, 2, 28)
    val days = (0L..2L).map { TrafficDay(start.plusDays(it)) }
    fun row(index: Int, direction: String, profile: String, down: Long, up: Long) {
        val key = TrafficKey(direction, profile, "work", "Работа", null, null)
        days[index].rows[key] = TrafficRow(key, up = up, down = down)
    }
    row(0, "proxy", "paid", 20, 2)
    row(0, "proxy", "second", 0, 3)
    row(1, "vpn", "vpn-one", 18, 1)
    row(2, "proxy", "paid", 0, 0)
    val paid = days.daily("proxy", "paid")
    check(paid.map { it.amount } == listOf(Usage(20, 2), null, Usage(0, 0)))
    check(paid[1].date == start.plusDays(1) && paid.totals()?.total == 22L)
    check(days.daily("proxy", null).totals() == Usage(20, 5))
    check(days.daily("vpn", null).totals() == Usage(18, 1))
    check(days.daily("direct", null).totals() == null)
}

/** Имя, сервер и подписка могут меняться. Постоянный ключ остаётся у одной группы. */
private fun checkGroupHistory() {
    val data = trafficSample()
    val video = data.groups.first().copy(name = "Медиа")
    val other = video.copy(id = "new", name = "Видео")
    val active = data.copy(groups = listOf(video, other))
    /** Создать переданный объём с именем на дату наблюдения. */
    fun row(id: String, name: String, profile: String, down: Long) =
        TrafficRow(TrafficKey("vpn", profile, id, name, null, null), down = down)
    val rows =
        listOf(
            row("video", "Видео", "a", 1_000_000_000L),
            row("video", "Медиа", "b", 2_000_000_000L),
            row("new", "Видео", "a", 500_000_000L),
            row("old1", "Видео", "a", 10),
            row("old2", "Видео", "b", 20),
        )
    val totals =
        active.trafficGroups(rows).associate { (name, items) -> name to items.sumOf { it.total } }
    check(totals["Медиа"] == 3_000_000_000L && totals["Видео"] == 500_000_000L)
    check(totals.size == 4 && totals.values.sum() == rows.sumOf { it.total })
    val same = data.copy(groups = listOf(video, other.copy(name = video.name)))
    check(same.trafficGroups(rows).map { it.first }.distinct().size == 4)
}

/** Выбор одного из двух профилей и отложенное изменение начала периода. */
private fun checkPeriodSelection() {
    val today = LocalDate.of(2026, 12, 20)
    val archive = TrafficArchive({ null }, { _, _ -> })
    val limits =
        listOf(
            TrafficLimit("other", 10_000_000_000, 12, 80, true),
            TrafficLimit("paid", 10_000_000_000, 5, 80, true),
        )
    for (day in listOf(10, 18)) {
        val packet = TrafficDay(today.withDayOfMonth(day))
        for (limit in limits) {
            val key = TrafficKey("proxy", limit.profile, "work", "Работа", null, null)
            val bytes =
                if (limit.profile == "other") 5L
                else if (day == 10) 1_000_000_000L else 2_000_000_000L
            packet.rows[key] = TrafficRow(key, down = bytes)
        }
        archive.add(packet)
    }
    val live = trafficSample().copy(limits = limits)
    val edited = live.copy(revision = newId(), limits = listOf(limits[0], limits[1].copy(day = 15)))
    val opened = TrafficPeriod(limits[1], today, live.revision)
    check(opened.current(live, today) && !opened.current(edited, today))
    val rows = archive.range(opened.start, opened.end).flatMap { it.rows.values }
    check(rows.filter { it.key.profile == opened.profile }.sumOf { it.total } == 3_000_000_000L)
    check(archive.seed(live.limits, today)[1].used == 3_000_000_000L)
    check(archive.seed(edited.limits, today)[1].used == 2_000_000_000L)
    check(TrafficDates.nextPeriod(LocalDate.of(2028, 2, 29), 31) == LocalDate.of(2028, 3, 31))
    check(TrafficDates.nextPeriod(today, 5) == LocalDate.of(2027, 1, 5))
    val failures = mutableSetOf<String>()
    val meter =
        TrafficMeter(SessionPlan(trafficSample()), listOf(TrafficSeed("paid", today)), today)
    check("paid" in meter.blocked(today, true, failures) && failures == setOf("paid"))
}

/** Проверить раздельные периоды, пропущенные дни и суммирование по двум выходам одной группы. */
private fun checkDailyOverview() {
    val today = LocalDate.of(2026, 12, 4)
    val archive = TrafficArchive({ null }, { _, _ -> })
    val limits =
        listOf(TrafficLimit("one", 1000, 1, 80, true), TrafficLimit("two", 1000, 3, 80, true))

    /** Записать порцию синтетического расхода только в память теста. */
    fun add(day: Int, profile: String, group: String, amount: Long) {
        val packet = TrafficDay(today.withDayOfMonth(day))
        val key = TrafficKey("proxy", profile, group, group, null, null)
        packet.rows[key] = TrafficRow(key, down = amount)
        archive.add(packet)
    }

    check(archive.seed(limits, today).none { it.recorded })
    add(4, "one", "empty", 0)
    check(archive.seed(limits, today).map { it.recorded } == listOf(true, false))
    add(1, "one", "calls", 10)
    add(1, "two", "calls", 20)
    add(4, "one", "calls", 24)
    add(4, "two", "calls", 16)
    add(4, "two", "work", 32)
    val overview = TrafficOverview(today)
    check(archive.seed(limits, today, overview).map { it.used } == listOf(34L, 48L))
    check(overview.days("one") == listOf(10L, null, null, 24L))
    check(overview.days("two") == listOf(null, 48L))
    check(overview.total("calls") == 40L && overview.total("work") == 32L)
    check(overview.total("bank") == null)
    val plain = TrafficOverview(today)
    archive.seed(emptyList(), today, plain)
    check(plain.total("calls") == 40L && plain.days("one").isEmpty())
}

/** Проверить даты коротких месяцев и различие между нулевым и неизвестным расходом. */
private fun checkTrafficDates(leap: LocalDate) {
    check(TrafficDates.period(leap, 31) == leap)
    check(TrafficDates.period(LocalDate.of(2028, 3, 29), 31) == leap)
    check(TrafficDates.period(LocalDate.of(2027, 2, 28), 31) == LocalDate.of(2027, 2, 28))
    check(TrafficDates.period(LocalDate.of(2027, 1, 1), 15) == LocalDate.of(2026, 12, 15))
    check(TrafficDates.format(null) == "Нет данных" && TrafficDates.format(0) == "0 Б")
    check(TrafficDates.format(300) == "300 Б")
    check(TrafficDates.format(10_000_000_000) == "10 ГБ")
    check(TrafficDates.format(2_400_000_000) == "2,4 ГБ")
}

/** Связать два VPN и рабочий прокси с тестовыми группами и лимитом. */
private fun trafficSample(): ClientSettings {
    val vpn = ServerSpec("hysteria2", "test.example", 443, "demo")
    return ClientSettings(
        catalog = java.io.File("../../shared/tests/catalog-v1.json").readText(),
        connections =
            listOf(
                ConnectionRecord("A", vpn, "a"),
                ConnectionRecord("B", vpn.copy(port = 8443), "b"),
                ConnectionRecord(
                    "Рабочий",
                    ServerSpec("https", "proxy.example", 443, "demo", "demo"),
                    "paid",
                    slot = 1,
                ),
            ),
        activeId = "paid",
        pools = listOf(ServerPool("Европа", listOf("a", "b"), "pool")),
        groups =
            listOf(
                RouteGroup(
                    "Видео",
                    listOf(RouteMember("service", "youtube")),
                    "video",
                    "pool",
                    "pool",
                ),
                RouteGroup(
                    "Работа",
                    listOf(RouteMember("service", "chatgpt"), RouteMember("service", "codex")),
                    "work",
                    "profile",
                    "paid",
                ),
            ),
        limits = listOf(TrafficLimit("paid", 10_000_000_000, 31, 80, true)),
    )
}

/** Сохранить прежнее назначение неизвестной программы до редактирования правила. */
private fun checkLegacyTrafficRules(data: ClientSettings) {
    val apps =
        RouteGroup("Список", listOf(RouteMember("android", "demo.player")), "v1-proxy", "active")
    val legacy = SessionPlan(data.copy(groups = listOf(apps), rest = RouteGroup.rest(false)).bindSavedRoutes())
    check(legacy.routes.single { it.legacyFallback }.id == "v1-proxy")
    val json = managedConfig(legacy.servers, legacy.routes, ProbePort())
    check(json.contains("via-v1-proxy"))
    val modern =
        SessionPlan(
            legacy.settings.copy(groups = listOf(apps.copy(target = "profile", ref = "paid")))
        )
    check(modern.routes.none { it.legacyFallback })
}

/** Не называть недоступный архив исчерпанным пакетом и не писать при построении прогноза. */
private fun checkForecast(data: ClientSettings) {
    val today = LocalDate.of(2028, 3, 20)
    val settings =
        data.copy(
            limits =
                listOf(
                    TrafficLimit("paid", 100, 5, 80, true),
                    TrafficLimit("later", 100, 12, 80, true),
                    TrafficLimit("notice", 100, 5, 80, false),
                )
        )
    val plan = SessionPlan(settings)
    val route = plan.routes.single { it.id == "work" }
    val archive =
        TrafficArchive(
            { if (it.dayOfMonth == 10) error("Read failed") else null },
            { _, _ -> error("Read-only forecast") },
        )
    val restrictions = archive.restrictions(settings, today)
    check(restrictions.closed == setOf("paid") && restrictions.unavailable == setOf("paid"))
    val failed = plan.forecast(route, restrictions, 0)
    check(failed.selected == ExitRoute.BLOCK && failed.accountingUnavailable)
    check("Учёт недоступен" in settings.stopReason(failed))
    check(
        "исчерпан" !in settings.stopReason(failed) && "Новый период" !in settings.stopReason(failed)
    )
    val next = settings.copy(limits = listOf(settings.limits.first().copy(day = 12)))
    check(
        SessionPlan(next).forecast(route, archive.restrictions(next, today), 0).selected == "paid"
    )
}

/** Проверить обработку отказов при запуске, выгрузке и повторном чтении расхода. */
private fun checkTrafficStorage(data: ClientSettings, leap: LocalDate) {
    val plan = SessionPlan(data)
    val storage = mutableMapOf<LocalDate, ByteArray>()
    var fail = false
    /** Открыть архив поверх общей памяти для имитации перезапуска. */
    fun open() =
        TrafficArchive(
            { storage[it]?.copyOf() },
            { day, bytes ->
                check(!fail)
                storage[day] = bytes.copyOf()
            },
        )

    val readOnly = open()
    fail = true
    val unavailable = readOnly.prepare(data.limits, leap)
    check(
        unavailable.single().unavailable &&
            "paid" in TrafficMeter(plan, unavailable, leap).blocked(leap)
    )
    fail = false
    check(!readOnly.prepare(data.limits, leap).single().unavailable)
    val archive = open()
    val meter = TrafficMeter(plan, archive.seed(data.limits, leap), leap)
    val paid = TrafficFlow("work", "paid", "chatgpt.com", "demo.work", false)
    val first = checkServiceAccounting(meter, paid, leap)
    archive.add(first)
    val text = storage.getValue(leap).toString(Charsets.UTF_8)
    check("googlevideo.com" !in text && "chatgpt.com" !in text && "password" !in text)

    val previous = open().seed(data.limits, leap)
    check(previous.single().warned && previous.single().used == 8_000_000_100L)
    val resumed = TrafficMeter(plan, previous, leap)
    check(resumed.add(paid, 0, 1_999_999_900, leap))
    check(resumed.blocked(leap) == setOf("paid"))
    val second = resumed.drain().single()
    check(second.alerts.isEmpty())
    fail = true
    check(runCatching { archive.add(second) }.isFailure)
    val route = plan.routes.single { it.id == "work" }
    val dirty = plan.forecast(route, archive.restrictions(data, leap), 0)
    check(dirty.accountingUnavailable && dirty.limitedProfile == "paid")
    fail = false
    archive.flush()
    val full = plan.forecast(route, archive.restrictions(data, leap), 0)
    check(!full.accountingUnavailable && full.limitedProfile == "paid")
    check("лимит исчерпан" in data.stopReason(full) && "Новый период" in data.stopReason(full))
    checkNewPeriod(plan, paid, open(), leap)

    storage[leap] = "{}".toByteArray()
    check(plan.forecast(route, open().restrictions(data, leap), 0).accountingUnavailable)
    val corrupt = open().seed(data.limits, leap)
    check(
        corrupt.single().unavailable &&
            TrafficMeter(plan, corrupt, leap).blocked(leap) == setOf("paid")
    )
}

/** Проверить смену сервера, учёт служебных байтов и однократное предупреждение. */
private fun checkServiceAccounting(
    meter: TrafficMeter,
    paid: TrafficFlow,
    leap: LocalDate,
): TrafficDay {
    val probe = TrafficFlow(null, "paid", "one.one.one.one", null, true)
    meter.add(
        TrafficFlow("video", "a", "r1.googlevideo.com", "demo.player", false),
        100,
        8_000_000_000,
        leap,
    )
    meter.add(
        TrafficFlow("video", "b", "i.ytimg.com", "demo.player", false),
        200,
        2_000_000_000,
        leap,
    )
    check(!meter.add(paid, 100, 7_999_999_899, leap))
    check(meter.add(probe, 0, 1, leap))
    check(!meter.add(paid, 0, 100, leap))
    val first = meter.drain().single()
    check(first.alerts.single() == "paid/2028-02-29")
    check(
        first.rows.values.filter { it.key.service == "YouTube" }.sumOf { it.total } ==
            10_000_000_300L
    )
    check(first.rows.values.single { it.key.group == "internal" }.total == 1L)
    check(first.rows.values.single { it.key.group == "work" }.key.service == null)
    check(meter.drain().isEmpty())
    return first
}

/** Сохранить прошлый расход при разблокировке в новом периоде и отключении остановки. */
private fun checkNewPeriod(
    plan: SessionPlan,
    paid: TrafficFlow,
    archive: TrafficArchive,
    leap: LocalDate,
) {
    val data = plan.settings
    val persisted = archive.seed(data.limits, leap)
    check(persisted.single().used == 10_000_000_000L)
    val cold = TrafficMeter(plan, persisted, leap)
    check(cold.blocked(leap) == setOf("paid"))
    val next = LocalDate.of(2028, 3, 31)
    check(cold.blocked(next).isEmpty())
    check(cold.add(paid, 0, 8_000_000_000, next))
    val days = archive.range(leap.minusDays(6), leap)
    check(
        days.size == 7 &&
            days
                .flatMap { it.rows.values }
                .filter { it.key.direction == "vpn" }
                .sumOf { it.total } == 10_000_000_300L
    )
    val noticeOnly = data.copy(limits = data.limits.map { it.copy(stop = false) })
    check(
        TrafficMeter(SessionPlan(noticeOnly), archive.seed(data.limits, leap), leap)
            .blocked(leap)
            .isEmpty()
    )
}

/** При параллельных передачах и выгрузках порог оплачиваемого профиля срабатывает один раз. */
private fun checkConcurrentTraffic(data: ClientSettings, date: LocalDate) {
    val workers = 8
    val packets = 4096
    val limit = TrafficLimit("paid", workers * packets * 10L, date.dayOfMonth)
    val settings = data.copy(limits = listOf(limit))
    val meter = TrafficMeter(SessionPlan(settings), listOf(TrafficSeed("paid", date)), date)
    val batches = ConcurrentLinkedQueue<TrafficDay>()
    val executor = Executors.newFixedThreadPool(workers)
    try {
        val writers =
            (0 until workers).map { worker ->
                executor.submit {
                    val paid = TrafficFlow("work", "paid", "chatgpt.com", "test.chat", false)
                    val video =
                        TrafficFlow("video", "a", "edge.googlevideo.com", "test.video", false)
                    repeat(packets) { packet ->
                        meter.add(paid, 2, 8, date)
                        meter.add(video, 10, 90, date)
                        if ((worker + packet) % 512 == 0) batches.addAll(meter.drain())
                    }
                }
            }
        writers.forEach { it.get(30, TimeUnit.SECONDS) }
    } finally {
        executor.shutdownNow()
    }
    batches.addAll(meter.drain())
    val totals = batches.flatMap { it.rows.values }
    check(totals.filter { it.key.profile == "paid" }.sumOf { it.total } == limit.bytes)
    check(
        totals.filter { it.key.direction == "vpn" }.sumOf { it.total } == workers * packets * 100L
    )
    check(batches.sumOf { it.alerts.size } == 1 && meter.blocked(date) == setOf("paid"))
}
