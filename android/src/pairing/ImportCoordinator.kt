// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.MutableStateFlow

/** Моноширинные цифры остаются в одной строке, экранный диктор произносит их по отдельности. */
@Composable
private fun ComparisonCode(digits: String) {
    CardGroup(background = Field) {
        BoxWithConstraints(
            Modifier.fillMaxWidth().padding(12.dp),
            contentAlignment = Alignment.Center,
        ) {
            val size = minOf(38f, maxWidth.value / (5f * LocalDensity.current.fontScale))
            Text(
                digits.chunked(3).joinToString(" "),
                Modifier.clearAndSetSemantics {
                    contentDescription = digits.toList().joinToString(" ")
                },
                color = Mint,
                fontFamily = FontFamily.Monospace,
                fontWeight = FontWeight.Bold,
                fontSize = size.sp,
                lineHeight = (size + 6).sp,
                maxLines = 1,
            )
        }
    }
}

/** Отмена панели закрывает сокет даже в ожидании подтверждения от компьютера. */
internal suspend fun Client.receive(ticket: String) = coroutineScope {
    requireIdle()
    val peer = PairClient()
    val code = MutableStateFlow("")
    val panel =
        launch(start = CoroutineStart.UNDISPATCHED) {
            try {
                sheets.show("Связь с ПК", accept = null, secure = true, compact = true) {
                    val digits by code.collectAsState()
                    if (digits.isBlank()) {
                        LinearProgressIndicator(Modifier.fillMaxWidth())
                        Caption("Проверяем QR-код и связь с ПК…")
                    } else {
                        Caption("Сверьте код на экранах телефона и ПК.", tone = Fore, size = 14)
                        ComparisonCode(digits)
                        Notice(
                            "Подтвердите передачу на ПК, только если все шесть цифр совпадают.",
                            Amber,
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
