// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.Activity
import android.app.Application
import android.content.Intent
import android.os.Bundle
import android.util.Log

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

    /** Передать образец в тот же обработчик, который принимает результат реального обмена. */
    override fun onActivityResumed(activity: Activity) {
        if (activity !is Main) return
        activity.application.unregisterActivityLifecycleCallbacks(this)
        activity.window.decorView.post {
            Log.i("RPCheck", "Profiles before review: " + activity.client.data.connections.size)
            activity.client.launch {
                while (!activity.client.loaded) kotlinx.coroutines.delay(20)
                activity.client.reviewTransfer(sampleTransfer())
            }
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
