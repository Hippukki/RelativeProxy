// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import kotlin.concurrent.thread

/**
 * Координатор получения и подтверждения импортируемых профилей.
 *
 * @property activity Экран, на котором пользователь проверяет пакет.
 */
internal class ImportCoordinator(private val activity: Main) {
    /** Текущая попытка обмена. */
    private var pending: PairClient? = null

    /** Закрыть соединение и исключить обработку запоздавшего ответа. */
    fun cancel() {
        pending?.close()
        pending = null
    }

    /**
     * Начать получение пакета по отсканированному коду.
     *
     * @param qr Содержимое приглашения RP1 или RP2.
     */
    fun receive(qr: String) {
        val client = PairClient()
        pending = client
        val dialog =
            activity.secureDialog(
                AlertDialog.Builder(activity)
                    .setTitle("Связь с Desktop")
                    .setMessage("Проверяем QR-код и связь с ПК…")
                    .setNegativeButton("Отмена") { _, _ -> cancel() }
                    .setOnCancelListener { cancel() }
            )

        thread {
            val payload =
                runCatching {
                        client.use {
                            it.receiveTransfer(qr) { code -> displayCode(client, dialog, code) }
                        }
                    }
                    .getOrNull()

            activity.runOnUiThread {
                if (pending !== client || activity.isDestroyed) return@runOnUiThread
                pending = null
                dialog.dismiss()
                if (payload == null) {
                    journal.warning("ImportFailed")
                    activity.info(
                        "Передача прервана",
                        "Проверьте время на обоих устройствах и подключение к одной сети. Убедитесь, что Desktop доступен в частной сети, и создайте новый QR-код.",
                    )
                } else activity.reviewTransfer(payload)
            }
        }
    }

    /**
     * Показать код сравнения для действующего обмена.
     *
     * @param client Источник кода.
     * @param dialog Окно ожидания.
     * @param code Шесть цифр для сравнения.
     */
    private fun displayCode(client: PairClient, dialog: AlertDialog, code: String) {
        activity.runOnUiThread {
            if (pending !== client || activity.isDestroyed) return@runOnUiThread
            dialog.setTitle("Код   " + code.chunked(3).joinToString("  "))
            dialog.setMessage(
                "Сверьте код на экранах телефона и ПК. Подтвердите передачу на ПК, только если все шесть цифр совпадают."
            )
        }
    }
}
