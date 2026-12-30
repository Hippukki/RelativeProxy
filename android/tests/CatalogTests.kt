// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.File
import java.nio.file.Files
import org.json.JSONArray
import org.json.JSONObject

private const val TAG_A = "20990101000000"
private const val TAG_B = "20990102000000"
private val fixtures = File("../../shared/tests")
private val metadata by lazy { JSONObject(File("../../shared/catalog/metadata.json").readText()) }

/** Подмена HTTP-ответов без изменения рабочего механизма проверки выпусков. */
private fun localRelease(tag: String, bytes: ByteArray): (String, Int) -> ByteArray {
    val name = "dlc.dat_plain.yml"
    val root = "https://github.com/v2fly/domain-list-community/releases/download/$tag/"
    val files =
        mapOf(
            name to bytes,
            "$name.sha256sum" to (V2FlyRelease.digest(bytes) + "  $name\n").toByteArray(),
        )
    val assets =
        files.map { (file, value) ->
            obj(
                "name" to file,
                "size" to value.size,
                "browser_download_url" to root + file,
                "digest" to "sha256:" + V2FlyRelease.digest(value),
            )
        }
    val manifest =
        obj(
                "tag_name" to tag,
                "draft" to false,
                "prerelease" to false,
                "assets" to JSONArray(assets),
            )
            .toString()
            .toByteArray()
    return { url, limit ->
        val response =
            if (url == CatalogDownload.LATEST) manifest else files.getValue(url.removePrefix(root))
        require(response.size <= limit)
        response
    }
}

/** Используем эти же условия для фактической проверки HTTPS через два направления. */
internal fun releasePlan(data: ClientSettings): ClientSettings {
    val bytes = File(fixtures, "v2fly-b.yml").readBytes()
    val release = V2FlyRelease(TAG_B, bytes, V2FlyRelease.digest(bytes))
    val directory = CatalogDirectory(release, metadata)
    return data.copy(catalog = directory.propose(data).build())
}

/** Реальный стартовый снимок и сценарии обновления без сети. */
internal fun checkCatalog(sample: ClientSettings) {
    val folder = Files.createTempDirectory("rp-catalog-").toFile()
    try {
        val store = store(folder)
        val runtime = Runtime.getRuntime()
        fun used() = runtime.totalMemory() - runtime.freeMemory()
        System.gc()
        val initial = used()
        val start = System.nanoTime()
        val directory = store.directory
        val release = directory.release
        val choices = directory.choices(ServiceCatalog.read(null))
        check(choices.toMap().getValue("youtube").startsWith("YouTube"))
        check(directory.shortcuts(ServiceCatalog.read(null)).none { it.second.startsWith("▶") })
        val time = (System.nanoTime() - start) / 1000000
        System.gc()
        val retained = used() - initial
        println(
            "V2Fly JVM " +
                release.tag +
                " sets=" +
                release.sets.size +
                " conditions=" +
                release.sets.values.sumOf { it.count } +
                " ms=" +
                time +
                " retained=" +
                retained
        )
        check(
            choices.size > 1500 &&
                choices.any { "npm" in it.second } &&
                choices.any { "категория" in it.second }
        )
        val github = release.rules(release.sets.getValue("github")).toList()
        check("domain:npmjs.org" in github && github.any { it.startsWith("full:") })
        check(release.sets.getValue("openai").unsupported > 0)
        val ads = release.rules(release.sets.getValue("category-ads")).toSet()
        check("domain:ads.youtube.com" in ads && "domain:youtube.com" !in ads)
        val migrated = store.migrate(sample)
        check(
            ServiceCatalog.read(migrated.catalog).services.size == 4 &&
                store.migrate(migrated) == migrated
        )
        val custom =
            sample.copy(catalog = sample.catalog?.replace("youtube-nocookie.com", "custom.test"))
        check(store.migrate(custom) == custom)
        checkUpdateLimit(directory)
        checkTransaction(folder, store, sample)
    } finally {
        folder.deleteRecursively()
    }
}

/** Лимит относится к выбранному результату, включая сохранённые версии наборов. */
private fun checkUpdateLimit(current: CatalogDirectory) {
    val ids = listOf("apple", "category-ecommerce", "adobe", "google")
    val release = current.release
    val earlier =
        ids.associateWith { id -> release.rules(release.sets.getValue(id)).drop(1).toMutableList() }
    earlier.getValue("google").add("regexp:^fixture$")
    val sites = RouteGroup("Сайты", ids.map { RouteMember("service", it) }, "sites", "direct")
    val empty = ClientSettings(groups = listOf(sites), rest = RouteGroup.rest(false))
    val original = limitDirectory(TAG_A, earlier).pin(empty)
    val data = empty.copy(catalog = original)
    check(ServiceCatalog.read(original).services.sumOf { it.members.size } == 4093)

    val update = current.propose(data)
    check(update.hasComplete && update.hasPartial && update.notice != null)
    val selected = update.build()
    val complete = ServiceCatalog.read(selected)
    check(complete.services.sumOf { it.members.size } == ClientSettings.MAX_RULES)
    check(complete.get("google").release == TAG_A && complete.get("apple").release == release.tag)
    val impact = CatalogImpact.compare(data, data.copy(catalog = selected))
    check(impact.added == 3 && impact.removed == 0)
    check(runCatching { update.build(true) }.exceptionOrNull() is DisplayIssue)
    check(update.build() == selected && data.catalog == original)

    // При сокращении частичного набора допустим только совместный вариант.
    repeat(4) { earlier.getValue("apple").add("domain:extra$it.test") }
    earlier.getValue("google").removeAt(0)
    val shrinking = limitDirectory(TAG_B, earlier).propose(data)
    check(runCatching { shrinking.build() }.exceptionOrNull() is DisplayIssue)
    val combined = ServiceCatalog.read(shrinking.build(true))
    check(combined.services.sumOf { it.members.size } == ClientSettings.MAX_RULES)
    check(combined.get("google").release == TAG_B && combined.get("adobe").release == TAG_A)
    check(data.catalog == original)
}

/** Формируем тестовый выпуск из условий стартового снимка, без отдельной базы адресов. */
private fun limitDirectory(tag: String, sets: Map<String, List<String>>): CatalogDirectory {
    val bytes =
        buildString {
                appendLine("lists:")
                for ((id, rules) in sets) {
                    appendLine("  - name: \"$id\"")
                    appendLine("    length: " + rules.size)
                    appendLine("    rules:")
                    for (rule in rules) appendLine("      - \"$rule\"")
                }
            }
            .toByteArray()
    return CatalogDirectory(V2FlyRelease(tag, bytes, V2FlyRelease.digest(bytes)), metadata)
}

private fun store(folder: File) =
    CatalogStore(folder, metadata) { File("../../shared/catalog/dlc.dat_plain.yml").readBytes() }

private fun checkTransaction(folder: File, store: CatalogStore, sample: ClientSettings) {
    val first = File(fixtures, "v2fly-a.yml").readBytes()
    val second = File(fixtures, "v2fly-b.yml").readBytes()
    val sourceA = localRelease(TAG_A, first)
    val sourceB = localRelease(TAG_B, second)
    val now = 1800000000L
    store.refresh(now - 7200, false) { _, _ -> throw java.io.IOException("Offline") }
    check(store.success == 0L && store.directory.release.tag == metadata.str("seed"))
    store.configure(false)
    check(!store.refresh(now, false, sourceA))
    check(store.refresh(now, true, sourceA) && store.directory.release.tag == TAG_A)
    store.configure(true)
    check(!store.refresh(now + 600, false, sourceB))
    val migration = store.directory.propose(sample)
    val notes = migration.notes
    val initial = sample.copy(rest = RouteGroup.rest(true), catalog = migration.build())
    check(notes.size == 2 && notes.all { "OpenAI" in it })
    check(
        ServiceCatalog.read(initial.catalog).get("codex").members ==
            ServiceCatalog.read(sample.catalog).get("codex").members
    )
    check(
        store.directory.pin(initial) == initial.catalog &&
            store.directory.propose(initial).build() == initial.catalog
    )
    fun add(data: ClientSettings, vararg ids: String): ClientSettings {
        val video = data.groups.first()
        val expanded = video.copy(items = video.items + ids.map { RouteMember("service", it) })
        val draft = data.copy(groups = listOf(expanded) + data.groups.drop(1))
        return draft.copy(catalog = store.directory.pin(draft))
    }
    val data = add(initial, "disappears", "partial")
    val video = sample.groups.first().copy(items = listOf(RouteMember("service", "partial-video")))
    val partial = sample.copy(revision = newId(), groups = listOf(video))
    val pinned = partial.copy(catalog = store.directory.pin(partial))
    val running = SessionPlan(data)
    check(store.refresh(now + 90000, false, sourceB) && store.directory.release.tag == TAG_B)
    check(running.index.match(null, "old.delivery.test").group.id == "video")
    check(running.index.match(null, "new.delivery.test").group.id == "default")
    val update = store.directory.propose(data)
    val candidate = data.copy(catalog = update.build())
    checkPartialUpdate(store, pinned)
    checkBrowserFallback(data, candidate)
    check(update.notes.size == 4 && store.notice(data) != null)
    check(
        CatalogImpact.compare(data, candidate).details.any {
            "old.delivery.test" in it && "платный прокси" in it && "потеря покрытия" in it
        }
    )
    store.configure(dismiss = TAG_B)
    check(
        store.notice(data) == null &&
            SessionPlan(data).index.match(null, "old.delivery.test").group.id == "video"
    )
    check(
        store.directory.choices(ServiceCatalog.read(data.catalog)).any { it.first == "new-player" }
    )
    val accepted = add(candidate, "new-player")
    checkAccepted(accepted)
    val restored =
        accepted.copy(
            catalog = ServiceCatalog.read(accepted.catalog).merge(ServiceCatalog.read(data.catalog))
        )
    val index = SessionPlan(restored).index
    check(
        index.match(null, "old.delivery.test").group.id == "video" &&
            index.match(null, "new.delivery.test").group.id == ExitRoute.DEFAULT
    )
    check(index.match(null, "only.new.test").group.id == "video")
    checkCommonService(sample, store.directory)
    checkRecovery(folder, store, sourceB, now + 90000)
}

/** Порядок групп не определяет, кому принадлежит общий адрес OpenAI. */
private fun checkCommonService(sample: ClientSettings, directory: CatalogDirectory) {
    val (video, work, bank, exception) = sample.groups
    val groups =
        listOf(
            video.copy(items = video.items + RouteMember("service", "codex")),
            work.copy(items = work.items.filterNot { it.name == "codex" }),
            bank,
            exception.copy(items = exception.items + RouteMember("domain", "shared.test")),
        )
    for (order in listOf(groups, groups.reversed())) {
        val original = sample.copy(groups = order, catalog = null)
        val draft = original.copy(catalog = directory.pin(original))
        val conflict = runCatching { SessionPlan(draft) }.exceptionOrNull()
        check(conflict is RuleConflict)
        val index = SessionPlan(conflict.resolve(draft, "work")).index
        check(index.match(null, "shared.test").group.id == "exception")
        check(index.match(null, "openai.test").group.id == "work")
    }
}

private fun checkAccepted(settings: ClientSettings) {
    val accepted = ClientSettings.read(JSONObject(settings.json().toString()))
    val plan = SessionPlan(accepted)
    for (host in
        listOf(
            "only.edge.test",
            "new.delivery.test",
            "child.player.test",
            "channel.youtube",
            "gone.test",
        )) check(plan.index.match(null, host).group.id == "video")
    for (host in
        listOf(
            "old.delivery.test",
            "nested.only.edge.test",
            "notonly.edge.test",
            "notyoutube.com",
        )) check(plan.index.match(null, host).group.id == "default")
    check(plan.index.match("example.bank", "only.edge.test").group.id == "bank")
    val exception = accepted.groups.last()
    val changed = exception.copy(items = exception.items + RouteMember("domain", "only.edge.test"))
    val manual = SessionPlan(accepted.copy(groups = accepted.groups.dropLast(1) + changed))
    check(manual.index.match(null, "only.edge.test").group.id == "exception")
    val failures = mapOf("a" to 0, "b" to 0, "paid" to 5)
    check(
        plan.choose(plan.routes.first(), failures, null, emptySet(), 0).selected == ExitRoute.BLOCK
    )
}

private fun checkRecovery(
    folder: File,
    initial: CatalogStore,
    source: (String, Int) -> ByteArray,
    last: Long,
) {
    var calls = 0
    fun count(url: String, size: Int): ByteArray {
        calls++
        return source(url, size)
    }
    initial.refresh(last + 60, true, ::count)
    check(calls == 1)
    val restarted = store(folder)
    check(restarted.directory.release.tag == TAG_B && restarted.dismissed)
    restarted.rollback()
    val saved = store(folder)
    saved.refresh(last + 100000, false, ::count)
    check(saved.directory.release.tag == TAG_A && calls == 2)
    val broken = localRelease("20990103000000", "lists:\n".toByteArray())
    saved.refresh(last + 200000, false, broken)
    check(saved.directory.release.tag == TAG_A && saved.success == last + 100000)
    check(!saved.refresh(last + 200001, false, broken))
    val tag = "20990104000000"
    val bytes = File(fixtures, "v2fly-b.yml").readBytes()
    val tampered = localRelease(tag, bytes)
    bytes[0]++
    saved.refresh(last + 210000, false, tampered)
    check(saved.success == last + 100000)
    bytes[0]--
    check(File(folder, "state.json.tmp").mkdir())
    saved.refresh(last + 220000, false, localRelease(tag, bytes))
    check(store(folder).directory.release.tag == TAG_A)
}

/** Добавление обычного домена при том же regexp заметно даже без других обновлений. */
private fun checkPartialUpdate(store: CatalogStore, data: ClientSettings) {
    val host = "new.stream-delivery.test"
    val running = SessionPlan(data)
    val update = store.directory.propose(data)
    check(update.hasPartial && !update.hasComplete && update.build() == data.catalog)
    check(store.notice(data)?.contains("частичным") == true && store.notice(data) == update.notice)
    val draft = data.copy(revision = newId(), catalog = update.build(includePartial = true))
    check(CatalogImpact.compare(data, draft).details.any { host in it })
    check(running.index.match(null, host).group.id == ExitRoute.DEFAULT)
    check(SessionPlan(draft).index.match(null, host).group.id == "video")
    check(
        store.notice(draft) == null && store.directory.propose(draft).build(true) == draft.catalog
    )
}

/** Потеря адреса даёт разные результаты для браузера, банка и остальных пакетов. */
private fun checkBrowserFallback(first: ClientSettings, second: ClientSettings) {
    val browser = "com.android.chrome"
    val groups =
        first.groups.map { group ->
            if (group.id == "work")
                group.copy(items = group.items + RouteMember("android", browser))
            else group
        }
    val before = first.copy(groups = groups, rest = RouteGroup.rest(false))
    val after = before.copy(catalog = second.catalog)
    val impact = CatalogImpact.compare(before, after)
    check(impact.summary.any { browser in it && "платный прокси" in it })
    check(impact.summary.any { "old.delivery.test" in it && "напрямую" in it })
    check(
        impact.details.any { "Всегда напрямую" in it } &&
            impact.summary.none { "example.bank" in it }
    )
    checkBrowserPolicy(before, browser, true)
    checkBrowserPolicy(after, browser, false)

    val excluded =
        CatalogImpact.compare(
            before.copy(excludedApps = listOf(browser)),
            after.copy(excludedApps = listOf(browser)),
        )
    check(excluded.details.none { browser in it })
    val covered =
        after.copy(
            groups =
                after.groups.map { group ->
                    if (group.id == "exception")
                        group.copy(items = group.items + RouteMember("domain", "delivery.test"))
                    else group
                }
        )
    check(
        CatalogImpact.compare(before, covered).details.any {
            "old.delivery.test" in it && "Исключение" in it && "потеря покрытия" !in it
        }
    )
}

/** Генерируем конфигурацию ядра из того же плана, которым пользуется инспектор. */
private fun checkBrowserPolicy(data: ClientSettings, browser: String, listed: Boolean) {
    val host = "old.delivery.test"
    val plan = SessionPlan(data)
    check(plan.index.match(browser, host).group.id == if (listed) "video" else "work")
    check(
        plan.index.match("other.app", host).group.id == if (listed) "video" else ExitRoute.DEFAULT
    )
    check(plan.index.match("example.bank", host).group.alwaysDirect)
    val route =
        JSONObject(managedConfig(plan.servers, plan.routes, ProbePort())).getJSONObject("route")
    val array = route.getJSONArray("rules")
    val rules =
        List(array.length()) { array.getJSONObject(it) }
            .filter { it.optString("action") == "route" }
    val app =
        rules.indexOfFirst {
            it.optJSONArray("package_name")?.strings(4096)?.contains(browser) == true
        }
    val domain =
        rules.indexOfFirst {
            it.optJSONArray("domain_suffix")?.strings(4096)?.contains(host) == true
        }
    check(
        rules[app].getString("outbound") == "via-work" && route.getString("final") == "via-default"
    )
    if (listed) check(domain in 0 until app && rules[domain].getString("outbound") == "via-video")
    else check(domain < 0)
}
