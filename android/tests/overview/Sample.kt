// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.graphics.Bitmap
import android.os.Handler
import android.os.Looper
import android.view.PixelCopy
import java.io.File
import java.time.LocalDate

/** Локальный пример для чистого эмулятора, без запуска VPN и подписок. */
internal fun Main.sampleSettings(): ClientSettings {
    val today = LocalDate.now()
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
                        listOf(RouteMember("android", "example.bank")),
                        "demo-bank",
                        "direct",
                        alwaysDirect = true,
                    ),
                ),
            rest = RouteGroup.rest(false),
            limits = listOf(TrafficLimit("demo-work", 10_000_000_000L, today.minusDays(20).dayOfMonth)),
        )

    val history = Vault.traffic(this)
    val office = TrafficKey("proxy", "demo-work", "demo-office", "Работа", "ChatGPT", null)
    val video = TrafficKey("vpn", "demo-de", "demo-video", "Видео", "YouTube", null)
    val bank = TrafficKey("direct", ExitRoute.DIRECT, "demo-bank", "Банк", null, null)
    val daily = listOf(80, 144, 52, 94, 89, 205, 76, 182, 146, 40, 82, 61, 190, 149, 56, 122, 85, 200, 107, 240)
    for ((i, volume) in daily.withIndex()) {
        val day = TrafficDay(today.minusDays((daily.lastIndex - i).toLong()))
        day.rows[office] = TrafficRow(office, down = volume * 1_000_000L)
        if (day.day == today) {
            day.rows[video] = TrafficRow(video, down = 8_700_000_000L)
            day.rows[bank] = TrafficRow(bank, down = 25_000_000L)
        }
        history.add(day)
    }
    return draft.copy(catalog = catalogs.directory.pin(draft))
}

/** Подставить только подтверждённые вымышленные ответы. */
internal fun sampleStatus(settings: ClientSettings) = Status(
    running = true,
    title = "Подключено",
    revision = settings.revision,
    decisions = mapOf(
        "demo-video" to RouteDecision("demo-de", "Видео"),
        "demo-office" to RouteDecision("demo-work", "Работа"),
        "demo-bank" to RouteDecision(ExitRoute.DIRECT, "Банк"),
        ExitRoute.DEFAULT to RouteDecision(ExitRoute.DIRECT, "По умолчанию"),
    ),
    checks = mapOf(
        "demo-de" to ExitReading(34, country = "DE"),
        "demo-work" to ExitReading(71, country = "NL"),
        ExitRoute.DIRECT to ExitReading(12, country = "US"),
    ),
)

/** Сохранить только представление примера после измерения и отрисовки его контролов. */
internal fun Main.captureSample() {
    check(Tunnel.state.running && Tunnel.state.confirmedExits == 3)
    val view = window.decorView
    view.postDelayed({
        val bitmap = Bitmap.createBitmap(view.width, view.height, Bitmap.Config.ARGB_8888)
        PixelCopy.request(window, bitmap, { status ->
            check(status == PixelCopy.SUCCESS)
            val image = File(getExternalFilesDir(null), "frame.png")
            image.outputStream().use { check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
            check(image.renameTo(File(getExternalFilesDir(null), "overview.png")))
        }, Handler(Looper.getMainLooper()))
    }, 1800)
}
