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
    check(payload.missing == mapOf("b" to "Хельсинки"))
    check(
        payload.data.subscriptions.single().url != null && !payload.data.subscriptions.single().auto
    )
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
    check(result.connections.size == 4 && result.current?.server == payload.data.current?.server)
    check(result.connections.first { it.id == "paid" } == original && result.activeId != "paid")
    check(result.limits.size == 2 && result.limits.first() == local.limits.first())
    check(
        result.limits.last().profile == result.activeId && result.excludedApps == local.excludedApps
    )
    val plan = SessionPlan(result)
    check(plan.routes.single { it.id == "video" }.servers.toSet() == setOf("a", "local"))
    check(plan.index.match("app.bank", "chatgpt.com").group.alwaysDirect)
    check(
        plan.index.match(null, "youtube.com").group.id ==
            plan.index.match(null, "twitch.tv").group.id
    )
    check(plan.index.match("app.video", null).group.id == "video")
    val repeat = TransferDraft(result, payload, setOf("app.bank"))
    repeat.useLimits = true
    repeat.access += "source"
    val repeated = repeat.preview()
    check(repeated == result)

    val noAccess = TransferDraft(ClientSettings(), payload, emptySet()).preview()
    check(noAccess.subscriptions.single().url == null)
    val restored = TransferDraft(noAccess, payload, emptySet())
    restored.access += "source"
    check(restored.preview().subscriptions.single().url != null)
    check(restored.preview().connections.size == noAccess.connections.size)
    val malformed =
        JSONObject()
            .put("version", 2)
            .put("settings", payload.data.json())
            .put("rules", true)
            .put("missing", JSONArray())
    check(runCatching { TransferBundle.read(malformed.toString()) }.isFailure)
    check(runCatching { TransferBundle.read(BundleV1().json().toString()) }.isFailure)
    draft.mapped["windows/bank.exe"] = "not.installed"
    check(runCatching { draft.preview() }.isFailure)
    check(local.json().toString() == before)
    println(
        "RP2 denial, consent, sealed links, mapping, independent rules, limits and repeated import passed"
    )
}
