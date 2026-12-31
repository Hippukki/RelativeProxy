// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray
import org.json.JSONObject

/**
 * Отправить решение тестового пользователя через отдельный процесс Desktop с временными ключами.
 */
private fun exchangeExtended(assembly: String, confirm: Boolean): TransferBundle? {
    val process =
        ProcessBuilder("dotnet", assembly, "--pair-local-v2")
            .redirectError(ProcessBuilder.Redirect.INHERIT)
            .start()
    try {
        val desktop = process.inputStream.bufferedReader()
        val qr = desktop.readLine()
        checkInvitation(qr, "RP2")
        check(runCatching { PairClient(LocalSocket()).use { it.receive(qr) {} } }.isFailure)
        val result = runCatching {
            PairClient(LocalSocket()).use { client ->
                client.receiveTransfer(qr) { code ->
                    check(desktop.readLine() == code)
                    process.outputStream.bufferedWriter().apply {
                        write(if (confirm) code else "deny")
                        newLine()
                        flush()
                    }
                }
            }
        }
        if (!confirm) {
            check(result.isFailure && desktop.readLine() == "built=0" && process.waitFor() == 1)
            return null
        }
        val payload = result.getOrThrow()
        check(desktop.readLine() == "built=1" && process.waitFor() == 0)
        check(runCatching { PairClient(LocalSocket()).use { it.receiveTransfer(qr) {} } }.isFailure)
        return payload
    } finally {
        process.destroyForcibly()
    }
}

/** Проверить отмену, сохранность локальных настроек и ручную замену отсутствующих ссылок. */
internal fun checkExtendedTransfer(assembly: String) {
    check(exchangeExtended(assembly, false) == null)
    val payload = requireNotNull(exchangeExtended(assembly, true))
    check(!payload.legacy && payload.rules && payload.data.connections.size == 2)
    check(payload.data.activeId == null && payload.data.allGroups.none { it.target == "active" })
    check(payload.missing == mapOf("b" to "Хельсинки"))
    check(
        payload.data.subscriptions.single().url != null && !payload.data.subscriptions.single().auto
    )
    val result = checkTransferMappings(payload)
    checkImportedPlan(result)
    checkCatalogVersionAfterTransfer(payload)
    checkRepeatedImport(result, payload)
    checkLinkPermission(payload)
    checkInvalidBundle(payload)
    println(
        "RP2 denial, consent, sealed links, mapping, independent rules, limits and repeated import passed"
    )
}

/** Согласовать замены, отделив их от локальных профилей, лимитов и исключений. */
private fun checkTransferMappings(payload: TransferBundle): ClientSettings {
    val vpn =
        ConnectionRecord(
            "Финляндия",
            ServerSpec("hysteria2", "local.example", 443, "local"),
            "local",
        )
    val original =
        ConnectionRecord(
            "Рабочий",
            ServerSpec("https", "own.example", 443, "own", "owner"),
            "paid",
            slot = 1,
        )
    val local =
        ClientSettings(
            activeId = original.id,
            catalog = java.io.File("../../shared/tests/catalog-v1.json").readText(),
            connections = listOf(original, vpn),
            limits = listOf(TrafficLimit("paid", 20)),
            excludedApps = listOf("private.app"),
        )
    val before = local.json().toString()
    val draft = TransferDraft(local, payload, setOf("app.bank", "app.video"))
    val profilesOnly = draft.preview()
    check(profilesOnly.groups.isEmpty() && profilesOnly.current == original)
    check(profilesOnly.subscriptions.single().url == null && profilesOnly.limits == local.limits)
    check(profilesOnly.manual.last().name == "Рабочий (2)" && profilesOnly.manual.last().slot == 2)
    draft.replaceRules = true
    val unresolved = draft.preview()
    check(unresolved.groups.single { it.id == "video" }.paused)
    check(unresolved.groups.single { it.id == "bank" }.items.single().kind == "windows")
    draft.access += "source"
    draft.useLimits = true
    draft.replacements["b"] = vpn.id
    draft.mapped["windows/bank.exe"] = "app.bank"
    draft.mapped["windows/player.exe"] = "app.video"
    val result = draft.preview()
    check(local.json().toString() == before && result.revision == local.revision)
    check(result.subscriptions.single().url == payload.data.subscriptions.single().url)
    val work = result.groups.single { it.id == "work" }
    val imported = result.connections.single { it.id == work.ref }
    val sent = payload.data.connections.single { it.id == "paid" }
    check(result.connections.size == 4 && imported.server == sent.server)
    check(result.connections.first { it.id == "paid" } == original)
    check(result.activeId == null && imported.id != "paid")
    check(result.limits.size == 2 && result.limits.first() == local.limits.first())
    check(
        result.limits.last().profile == imported.id && result.excludedApps == local.excludedApps
    )
    draft.mapped["windows/bank.exe"] = "not.installed"
    check(runCatching { draft.preview() }.isFailure)
    check(local.json().toString() == before)
    return result
}

/** Проверить итоговые назначения сервисов и сопоставленных программ. */
private fun checkImportedPlan(result: ClientSettings) {
    val plan = SessionPlan(result)
    val video = result.groups.single { it.id == "video" }
    check(video.groupIcon == "rocket" && video.groupColor == "mint")
    check(result.rest.groupIcon == null && result.rest.groupColor == "blue")
    check(plan.routes.single { it.id == "video" }.servers.toSet() == setOf("a", "local"))
    check(plan.index.match("app.bank", "chatgpt.com").group.alwaysDirect)
    check(
        plan.index.match(null, "youtube.com").group.id ==
            plan.index.match(null, "twitch.tv").group.id
    )
    check(plan.index.match("app.video", null).group.id == "video")
    check(plan.index.match(null, "only.edge.test").group.id == "video")
    check(plan.index.match(null, "child.only.edge.test").group.id == ExitRoute.DEFAULT)
    check(ServiceCatalog.read(result.catalog).get("youtube").release == "20990102000000")
    check(ServiceCatalog.read(result.catalog).get("discord").source == null)
}

/** При повторной передаче того же пакета не дублировать данные. */
private fun checkRepeatedImport(result: ClientSettings, payload: TransferBundle) {
    val repeat = TransferDraft(result, payload, setOf("app.bank"))
    repeat.useLimits = true
    repeat.access += "source"
    val repeated = repeat.preview()
    check(repeated == result)
}

/** Переносить ссылку обновления только при самостоятельном разрешении. */
private fun checkLinkPermission(payload: TransferBundle) {
    val empty = ClientSettings()
    val noAccess = TransferDraft(empty, payload, emptySet()).preview()
    check(noAccess.activeId == null && noAccess.rest == empty.rest && !noAccess.needsTunnel)
    check(noAccess.subscriptions.single().url == null)
    val restored = TransferDraft(noAccess, payload, emptySet())
    restored.access += "source"
    check(restored.preview().subscriptions.single().url != null)
    check(restored.preview().connections.size == noAccess.connections.size)
}

/** Отклонить пакет с неполным списком ссылок или другой версией протокола. */
private fun checkInvalidBundle(payload: TransferBundle) {
    val malformed =
        JSONObject()
            .put("version", 2)
            .put("settings", payload.data.json())
            .put("rules", true)
            .put("missing", JSONArray())
    check(runCatching { TransferBundle.read(malformed.toString()) }.isFailure)
    check(runCatching { TransferBundle.read(BundleV1().json().toString()) }.isFailure)
}

/** Старое и новое представления RP2 не переносят номер чужого файла на наборы телефона. */
private fun checkCatalogVersionAfterTransfer(payload: TransferBundle) {
    val personal =
        ServiceDefinition(
            "personal",
            "Свои сайты",
            listOf("private.test"),
            emptyList(),
            emptyList(),
            "Личный набор",
        )
    fun local(version: Int) =
        JSONObject()
            .put("version", version)
            .put("services", JSONArray().put(personal.json()))
            .toString()

    val phone = ClientSettings(catalog = local(10))
    val received = ServiceCatalog.read(payload.data.catalog)
    val selected = received.services.filter { it.source != null }
    check(selected.isNotEmpty())
    for (foreignVersion in listOf(0, 7, 42)) {
        val packed =
            JSONObject(requireNotNull(received.pack(selected))).put("localVersion", foreignVersion)
        val video = payload.data.groups.single { it.id == "video" }
        val data = payload.data.copy(catalog = packed.toString(), groups = listOf(video))
        val encoded =
            JSONObject()
                .put("version", 2)
                .put("rules", true)
                .put("settings", data.json())
                .put(
                    "missing",
                    JSONArray().put(JSONObject().put("id", "b").put("name", "Запасной")),
                )
        val incoming = TransferBundle.read(encoded.toString())
        val draft = TransferDraft(phone, incoming, emptySet())
        draft.replaceRules = true
        val reloaded = ClientSettings.read(JSONObject(draft.preview().json().toString()))
        val merged = ServiceCatalog.read(reloaded.catalog)
        check(merged.version == 10 && merged.get("personal").members == personal.members)
        check(merged.get("youtube").members == received.get("youtube").members)
        check(merged.get("youtube").release == received.get("youtube").release)
        check(runCatching { merged.importLocal(ServiceCatalog.read(local(9))) }.isFailure)
        check(ServiceCatalog.read(merged.importLocal(ServiceCatalog.read(local(11)))).version == 11)
        check(
            ServiceCatalog.read(
                    ServiceCatalog.read(null).receive(ServiceCatalog.read(data.catalog))
                )
                .version == 0
        )
    }
}
