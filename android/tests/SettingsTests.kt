// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONObject

/**
 * Проверить миграцию профилей, стабильность ссылок и совместимость снимка с Desktop.
 *
 * @param old Набор с несколькими профилями и ручными исключениями.
 * @param desktop Путь к тестовой сборке Desktop при проверке обеих платформ.
 */
internal fun checkSettings(old: BundleV1, desktop: String?) {
    val data = ClientSettings.migrate(old)
    check(data.activeProfile == old.activeProfile && data.profiles == old.profiles)
    check(data.groups.none { it.alwaysDirect })
    check(data.effectiveRules.items.toSet() == old.effectiveRules.items.toSet())
    val decoded = ClientSettings.read(JSONObject(data.json().toString()))
    check(decoded == data)
    check(decoded.merge(old) == data)
    val profile = requireNotNull(data.activeProfile)
    val renamed = data.withProfile(data.active, profile.copy(name = "Новый"))
    check(renamed.activeId == data.activeId && renamed.activeProfile?.name == "Новый")
    check(renamed.copy(connections = renamed.connections.reversed()).activeProfile?.name == "Новый")
    val removed = renamed.removeProfile(renamed.active)
    check(removed.activeId == null)
    val second = removed.withProfile(-1, profile)
    check(second.current?.slot == renamed.current?.slot && second.activeId != renamed.activeId)
    check(runCatching { ClientSettings.read(data.json().put("version", 3)) }.isFailure)
    check(runCatching { ClientSettings.read(data.json().put("connections", false)) }.isFailure)
    check(
        runCatching { data.copy(connections = data.connections + data.connections.first()) }
            .isFailure
    )
    val pinned =
        RouteGroup(
            "Ещё",
            listOf(RouteMember("domain", "test.example")),
            target = "profile",
            ref = renamed.activeId,
        )
    val withPin = second.copy(groups = second.groups + pinned)
    check(withPin.connections.none { it.id == pinned.ref })
    check(runCatching { withPin.effectiveRules }.isFailure)
    check(ClientSettings.read(JSONObject(withPin.json().toString())) == withPin)
    if (desktop != null) {
        val proc =
            ProcessBuilder("dotnet", desktop, "--settings-v2")
                .redirectError(ProcessBuilder.Redirect.INHERIT)
                .start()
        val snapshot =
            ClientSettings.read(
                JSONObject(proc.inputStream.bufferedReader(Charsets.UTF_8).readText())
            )
        check(proc.waitFor() == 0)
        check(snapshot.current?.slot == 3 && snapshot.activeProfile?.name == "Рабочий")
        check(snapshot.limits.single().bytes == 10_000_000_000L)
        check(
            snapshot.connections.map { it.server.scheme }.toSet() ==
                setOf("https", "vless-tcp", "vless-grpc", "hysteria2")
        )
        check(snapshot.effectiveRules.unresolvedCount == 2)
        check(ClientSettings.read(JSONObject(snapshot.json().toString())) == snapshot)
    }
    println("Settings v2 migration, stable profile references and contract passed")
}
