// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray

/** Вымышленные адреса для просмотра RP2 и проверки экранов. В рабочий APK не включаются. */
internal fun clientSample(): ClientSettings {
    val draft =
        ClientSettings(
            activeId = "demo-work",
            connections =
                listOf(
                    ConnectionRecord(
                        "Франкфурт",
                        ServerSpec("hysteria2", "de.example", 443, "fixture"),
                        "demo-de",
                        source = "demo",
                        country = "DE",
                        favorite = true,
                    ),
                    ConnectionRecord(
                        "Хельсинки",
                        ServerSpec("hysteria2", "fi.example", 443, "fixture"),
                        "demo-fi",
                        source = "demo",
                        country = "FI",
                    ),
                    ConnectionRecord(
                        "Рабочий",
                        ServerSpec("https", "office.example", 443, "fixture", "demo"),
                        "demo-work",
                        slot = 1,
                        country = "NL",
                    ),
                ),
            subscriptions = listOf(SubscriptionRecord("Европа", null, "demo")),
            pools =
                listOf(
                    ServerPool(
                        "Серверы видео",
                        listOf("demo-de", "demo-fi"),
                        "demo-pool",
                        country = "DE",
                    )
                ),
            groups =
                listOf(
                    RouteGroup(
                        "Видео",
                        listOf(
                            RouteMember("service", "youtube"),
                            RouteMember("service", "twitch"),
                        ),
                        "demo-video",
                        "pool",
                        "demo-pool",
                    ),
                    RouteGroup(
                        "Работа",
                        listOf(
                            RouteMember("service", "chatgpt"),
                            RouteMember("service", "codex"),
                        ),
                        "demo-office",
                        "profile",
                        "demo-work",
                    ),
                    RouteGroup(
                        "Банк",
                        listOf(RouteMember("windows", "bank.exe")),
                        "demo-bank",
                        "direct",
                        alwaysDirect = true,
                    ),
                ),
            rest = RouteGroup.rest(false),
            limits = listOf(TrafficLimit("demo-work", 10_000_000_000L)),
        )
    return draft.copy(catalog = catalogs.directory.pin(draft))
}

/** Сформировать пример с двумя VPN, прокси, системным приложением и общим прямым маршрутом. */
internal fun sampleTransfer(): TransferBundle {
    val settings = clientSample()
    return TransferBundle.read(
        obj(
                "version" to 2,
                "settings" to settings.json(),
                "rules" to true,
                "missing" to JSONArray(),
            )
            .toString()
    )
}
