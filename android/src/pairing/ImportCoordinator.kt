// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.MutableStateFlow

/** Отмена панели закрывает сокет даже в ожидании подтверждения от компьютера. */
internal suspend fun Client.receive(ticket: String) = coroutineScope {
    requireIdle()
    val peer = PairClient()
    val code = MutableStateFlow("")
    val panel =
        launch(start = CoroutineStart.UNDISPATCHED) {
            try {
                sheets.show("Связь с Desktop", accept = null, secure = true) {
                    val digits by code.collectAsState()
                    if (digits.isBlank()) {
                        LinearProgressIndicator(Modifier.fillMaxWidth())
                        Caption("Проверяем QR-код и связь с ПК…")
                    } else {
                        Title(digits.chunked(3).joinToString("  "), size = 38, color = Mint)
                        Caption(
                            "Сверьте код на экранах телефона и ПК. Подтвердите передачу на ПК, только если все шесть цифр совпадают."
                        )
                    }
                }
            } finally {
                peer.close()
            }
        }
    val incoming =
        try {
            withContext(Dispatchers.IO) {
                runCatching {
                    peer.use { it.receiveTransfer(ticket) { value -> code.value = value } }
                }
                    .getOrNull()
            }
        } finally {
            code.value = ""
        }
    if (!panel.isActive) return@coroutineScope
    panel.cancelAndJoin()
    if (incoming == null) {
        journal.warning("ImportFailed")
        sheets.info(
            "Передача прервана",
            "Проверьте время на обоих устройствах и подключение к одной частной сети. Создайте новый QR-код на ПК.",
        )
    } else reviewTransfer(incoming)
}
