// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.ByteArrayInputStream
import java.io.File
import java.util.Base64

/** Прочитать те же тестовые ответы и проверить сохранение выбора, что и на Windows. */
internal fun checkSubscriptions() {
    val directory = File("../../shared/tests")
    val plain = File(directory, "subscription.txt").readText().replace("\r", "").trim()
    val preview = checkSubscriptionFormats(directory, plain)
    val source = SubscriptionRecord("Личная", "https://provider.test/demo", auto = true)
    val saved = initialSubscription(source, preview)
    checkSubscriptionDevice(source)
    checkDeviceResponses(saved, source, plain)
    checkSubscriptionUpdates(saved, source, plain)
    checkRetiredServers(saved, source, plain)
    checkIndependentSources(saved, preview)
    checkSubscriptionSafety()
    checkAmbiguousAccounts(source)
    checkSubscriptionRemoval(saved)
    println("Subscription formats, updates, limits and failure cases passed")
}

/** Проверить согласие на привязку, устойчивость ID и его изоляцию между провайдерами. */
private fun checkSubscriptionDevice(source: SubscriptionRecord) {
    val old = source.json().apply { remove("sendDeviceId") }
    val uri = SubscriptionClient.address(requireNotNull(source.url))
    val normal =
        SubscriptionClient.requestHeaders(uri, SubscriptionRecord.read(old).sendDeviceId) {
            error("Unexpected key access")
        }
    check("X-HWID" !in normal && "X-Device-OS" !in normal)
    val approved = source.copy(sendDeviceId = true)
    val saved = SubscriptionRecord.read(approved.json())
    check(saved == approved)
    fun id(url: String, seed: Byte = 1): String {
        val headers =
            SubscriptionClient.requestHeaders(SubscriptionClient.address(url), saved.sendDeviceId) {
                ByteArray(32) { seed }
            }
        check(headers["X-Device-OS"] == "Android")
        return headers.getValue("X-HWID")
    }
    val id = id(source.url)
    check(Regex("[A-F0-9]{32}").matches(id))
    check(id == id("https://PROVIDER.test:443/reissued"))
    check(id != id("https://another.test/demo") && id != id(source.url, 2))
    check(runCatching { SubscriptionClient.requestHeaders(uri, true) { byteArrayOf() } }.isFailure)
}

/** Отличить служебные строки в HTTP 200 от настоящей подписки с двумя серверами. */
private fun checkDeviceResponses(saved: ClientSettings, source: SubscriptionRecord, plain: String) {
    val flags =
        mutableMapOf(
            "x-hwid-active" to "true",
            "x-hwid-limit" to "true",
            "x-hwid-not-supported" to "true",
        )
    var reads = 0
    fun read(code: Int = 200, sent: Boolean = false) =
        SubscriptionClient.readResponse(code, sent, flags::get) {
            reads++
            plain.lines().drop(1).take(2).joinToString("\n")
        }
    val required = read()
    val failed = SubscriptionChange.prepare(saved, source, required, 250)
    check(required.requiresDeviceId && required.items.isEmpty() && failed.error != null)
    check(failed.next.connections == saved.connections && failed.next.current == saved.current)
    check(failed.next.subscriptions.single().lastSuccess == 200L)
    check(runCatching { read(sent = true) }.exceptionOrNull() is DisplayIssue)
    check(runCatching { read(302) }.exceptionOrNull() is DisplayIssue)
    check(read(404).requiresDeviceId)
    flags.remove("x-hwid-not-supported")
    check(runCatching { read(sent = true) }.exceptionOrNull() is DisplayIssue)
    flags.remove("x-hwid-limit")
    flags["x-hwid-max-devices-reached"] = "TRUE"
    check(runCatching { read(sent = true) }.exceptionOrNull() is DisplayIssue)
    check(reads == 0)
    flags.remove("x-hwid-max-devices-reached")
    flags["x-hwid-not-supported"] = "false"
    flags["subscription-userinfo"] = "total=1000"
    val accepted = read(sent = true)
    check(!accepted.requiresDeviceId && accepted.available == 2 && accepted.total == 1000L)
}

/** Сравнить поддерживаемые форматы и отклонить неподходящие источники. */
private fun checkSubscriptionFormats(directory: File, plain: String): SubscriptionPreview {
    val encoded = Base64.getEncoder().withoutPadding().encodeToString(plain.toByteArray())
    for (content in listOf(plain, encoded, File(directory, "subscription.json").readText())) {
        val result = SubscriptionParser.parse(content)
        check(result.available == 3 && result.items.size == 4)
        check(result.items.map { it.country } == listOf("DE", "FI", "SE", "FR"))
        check(
            result.items[0].server?.flow == "xtls-rprx-vision" &&
                result.items[1].server?.password == "demo+auth:test"
        )
        check(result.items[2].server?.serviceName == "test/grpc")
        check(result.items[3].reason?.contains("XHTTP") == true)
    }
    val preview = SubscriptionParser.parse(plain)
    check(preview.upload == 200L && preview.download == 300L && preview.total == 10_000_000_000L)
    check(SubscriptionParser.parse(plain, "total=0; expire=0").total == null)
    val multi =
        SubscriptionParser.parse(plain.replace("type=grpc", "type=grpc&mode=multi")).items[2]
    check(multi.server == null && multi.reason?.contains("multi") == true && multi.country == "SE")
    for (link in
        listOf(
            "http://provider.test/",
            "https://user:pass@provider.test/",
            "https://127.0.0.1/token",
        )) {
        check(runCatching { SubscriptionClient.address(link) }.isFailure)
    }
    return preview
}

/** Создать связанный с группой профиль и проверить поведение простого режима. */
private fun initialSubscription(
    source: SubscriptionRecord,
    preview: SubscriptionPreview,
): ClientSettings {
    val initial = ClientSettings()
    val first = SubscriptionChange.prepare(initial, source, preview, 200)
    check(initial.connections.isEmpty() && first.added == 3)
    val chosen = first.next.connections.first().copy(favorite = true)
    val active = first.next.copy(activeId = chosen.id, single = true)
    val plan = SessionPlan(active)
    check(
        plan.routes.single().servers.single() == chosen.id && plan.servers.keys == setOf(chosen.id)
    )
    check(plan.expired(chosen.id, 2200000000L))
    val removedActive = SessionPlan(active.copy(activeId = "removed"))
    check(
        removedActive.routes.single().servers.isEmpty() &&
            !removedActive.routes.single().allowDirect
    )
    File("config-probe.json").writeText(testServerConfig(chosen.server, ProbePort()))
    val pool = ServerPool("Европа", listOf(chosen.id))
    val group =
        RouteGroup(
            "Видео",
            listOf(RouteMember("service", "youtube")),
            target = "pool",
            ref = pool.id,
        )
    val saved =
        first.next.copy(
            connections = listOf(chosen) + first.next.connections.drop(1),
            activeId = chosen.id,
            rest = RouteGroup.rest(false).copy(target = "profile", ref = chosen.id),
            pools = listOf(pool),
            groups = listOf(group),
            catalog = File("../../shared/tests/catalog-v1.json").readText(),
        )
    check(SubscriptionChange.find(saved, source.url + "#client")?.id == source.id)
    return saved
}

/** Сохранить серверы при отказе и перестановке, отличить истечение от ошибки ввода ссылки. */
private fun checkSubscriptionUpdates(
    saved: ClientSettings,
    source: SubscriptionRecord,
    plain: String,
) {
    val failed = SubscriptionChange.failure(saved, source.id, SubscriptionClient.explain(403), 250)
    check(
        failed.subscriptions.single().lastSuccess == 200L && failed.connections == saved.connections
    )
    check(
        !SubscriptionClient.due(failed.subscriptions.single(), 300) &&
            SubscriptionClient.due(failed.subscriptions.single(), 4000)
    )
    val rows = plain.lines()
    val reordered =
        listOf(rows[3], rows[2], rows[1].replace("Berlin", "Frankfurt"), rows[4]).joinToString("\n")
    val updated =
        SubscriptionChange.prepare(failed, source, SubscriptionParser.parse(reordered), 300)
    check(
        updated.next.current?.favorite == true &&
            updated.next.current?.name?.contains("Frankfurt") == true &&
            updated.added == 0 &&
            updated.removed.isEmpty()
    )
    check(
        SubscriptionChange.prepare(saved, source, SubscriptionParser.parse(""), 320)
            .next
            .connections == saved.connections
    )
    val expired =
        SubscriptionChange.prepare(
            saved,
            source,
            SubscriptionParser.parse(plain, "expire=300"),
            330,
        )
    check(expired.error != null && expired.next.subscriptions.single().expired(330))
    val invalidEdit =
        SubscriptionChange.prepare(
            saved,
            source.copy(url = "https://provider.test/new-address"),
            SubscriptionParser.parse(plain, "expire=300"),
            330,
        )
    check(invalidEdit.error != null && invalidEdit.next == saved)
    val partial =
        SubscriptionChange.prepare(
            saved,
            source,
            SubscriptionParser.parse(rows[2] + "\ninvalid"),
            340,
        )
    check(partial.removed.isEmpty() && partial.next.connections.size == 3)
}

/** Проверить явное сопоставление недоступных узлов и конфликт с резервом. */
private fun checkRetiredServers(saved: ClientSettings, source: SubscriptionRecord, plain: String) {
    val rows = plain.lines()
    val chosen = requireNotNull(saved.current)
    val pool = saved.pools.single()
    val group = saved.groups.single()
    val removal = SubscriptionChange.prepare(saved, source, SubscriptionParser.parse(rows[2]), 350)
    check(
        removal.removed.size == 2 &&
            removal.next.current == null &&
            removal.affected.contains("Видео")
    )
    check(removal.next.pools.single() == pool)
    check(removal.unresolved.single().id == chosen.id)
    val replacement = removal.next.connections.single()
    val remapped = removal.resolve(mapOf(chosen.id to replacement.id))
    check(
        remapped.activeId == replacement.id &&
            remapped.pools.single().members.single() == replacement.id
    )
    check(removal.next.current == null && saved.current == chosen)
    check(runCatching { removal.resolve(mapOf(chosen.id to "unknown")) }.isFailure)
    val conflict =
        saved.copy(groups = listOf(group.copy(failure = "backup", backup = replacement.id)))
    check(runCatching { conflict.removeConnection(chosen.id, replacement.id) }.isFailure)
}

/** Сохранить независимость одинаковых серверов разных поставщиков. */
private fun checkIndependentSources(saved: ClientSettings, preview: SubscriptionPreview) {
    val chosen = requireNotNull(saved.current)
    val second =
        SubscriptionChange.prepare(
            saved,
            SubscriptionRecord("Ещё", "https://provider.test/second"),
            preview,
            360,
        )
    check(second.next.connections.size == 6 && second.next.current == chosen)
}

/** Проверить ограничения размера и глубины ответа и безопасность подписей. */
private fun checkSubscriptionSafety() {
    check(
        runCatching {
                SubscriptionClient.read(
                    ByteArrayInputStream(ByteArray(SubscriptionParser.MAX_BYTES + 1)),
                    Long.MAX_VALUE,
                )
            }
            .isFailure
    )
    val masked =
        SubscriptionParser.parse("hy2://secret@test.example#https%3A%2F%2Fbad.example%2Fsecret")
    check(!masked.items.first().name.contains("secret"))
    check(SubscriptionParser.parse("hy2://demo@test.example/?insecure=1").available == 0)
    check(SubscriptionParser.parse("[".repeat(70) + "]".repeat(70)).available == 0)
}

/** Согласовать удаление связанного профиля и выбор явной замены. */
private fun checkSubscriptionRemoval(saved: ClientSettings) {
    val chosen = requireNotNull(saved.current)
    val removed = saved.removeConnection(chosen.id, null)
    check(removed.groups.single().paused && removed.rest.paused)
    val changed = saved.removeConnection(chosen.id, saved.connections[1].id)
    check(changed.pools.single().members.single() == changed.activeId)
}

/** Не приписывать выбор другому аккаунту на том же сервере по порядку или отображаемому имени. */
private fun checkAmbiguousAccounts(source: SubscriptionRecord) {
    val first = "hy2://first@node.example:443#First"
    val second = "hy2://second@node.example:443#Second"
    val changed = "hy2://new@node.example:443#First"
    val preview = SubscriptionParser.parse("$first\n$second\n$first")
    val initial = SubscriptionChange.prepare(ClientSettings(), source, preview, 100).next
    check(initial.connections.size == 2)
    val favorite = initial.connections.first().copy(favorite = true)
    val saved =
        initial.copy(
            activeId = favorite.id,
            connections = listOf(favorite, initial.connections.last()),
        )

    val ambiguous = SubscriptionParser.parse("$changed\nhy2://another@node.example:443#Second")
    val reset = SubscriptionChange.prepare(saved, source, ambiguous, 200)
    check(reset.added == 2 && reset.unresolved.single().id == saved.activeId)
    check(reset.next.current == null && reset.next.connections.none { it.favorite })

    val unique = SubscriptionParser.parse("$second\n$changed")
    val update = SubscriptionChange.prepare(saved, source, unique, 200)
    check(update.added == 0 && update.removed.isEmpty())
    check(update.next.current?.favorite == true && update.next.current?.server?.password == "new")
}
