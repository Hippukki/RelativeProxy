// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.Activity
import android.app.Application
import android.content.Intent
import android.os.Bundle
import android.util.Log
import org.json.JSONArray

/**
 * Показать обычный диалог импорта на эмуляторе. Решение о сохранении остаётся за пользователем.
 * Этого класса и команды запуска нет в прикладном APK.
 */
internal class TransferReview : Application.ActivityLifecycleCallbacks {
    /** Открыть основное окно и подписаться только на ближайший запуск этой формы. */
    fun open(activity: Activity) {
        activity.application.registerActivityLifecycleCallbacks(this)
        activity.startActivity(Intent(activity, Main::class.java))
        activity.finish()
    }

    /** Сформировать пример с двумя VPN, прокси, системным приложением и общим прямым маршрутом. */
    private fun sample(): TransferBundle {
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
        val settings = draft.copy(catalog = catalogs.directory.pin(draft))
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

    /** Передать образец в тот же обработчик, который принимает результат реального обмена. */
    override fun onActivityResumed(activity: Activity) {
        if (activity !is Main) return
        activity.application.unregisterActivityLifecycleCallbacks(this)
        activity.window.decorView.post {
            Log.i("RPCheck", "Profiles before review: " + activity.data.connections.size)
            activity.reviewTransfer(sample())
        }
    }

    /** Дополнительные действия при создании не требуются. */
    override fun onActivityCreated(activity: Activity, state: Bundle?) = Unit

    /** Начало показа не меняет настройки. */
    override fun onActivityStarted(activity: Activity) = Unit

    /** Смена фокуса не применяет данные. */
    override fun onActivityPaused(activity: Activity) = Unit

    /** Остановка не применяет данные. */
    override fun onActivityStopped(activity: Activity) = Unit

    /** Не записывать содержимое набора в состояние Android. */
    override fun onActivitySaveInstanceState(activity: Activity, state: Bundle) = Unit

    /** При закрытии формы дополнительных ресурсов нет. */
    override fun onActivityDestroyed(activity: Activity) = Unit
}
