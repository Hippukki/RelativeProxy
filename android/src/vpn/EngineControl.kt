// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import io.nekohasekai.libbox.CommandClient
import io.nekohasekai.libbox.CommandClientOptions
import io.nekohasekai.libbox.ConnectionEvents
import io.nekohasekai.libbox.Libbox

/** Подключение к командам того же экземпляра libbox без сетевого порта управления. */
internal class EngineControl(
    receive: ((ConnectionEvents) -> Unit)? = null,
    onFailure: () -> Unit = {},
) : AutoCloseable {
    val meter = Meter(receive, onFailure)
    private val client: CommandClient =
        Libbox.newCommandClient(
            meter,
            CommandClientOptions().apply {
                addCommand(Libbox.CommandStatus)
                addCommand(Libbox.CommandLog)
                if (receive != null) addCommand(Libbox.CommandConnections)
                statusInterval = if (receive == null) 1_000_000_000L else 250_000_000L
            },
        )

    /** Открыть локальный канал после старта VPN. */
    fun connect() {
        try {
            client.connect()
        } catch (e: Exception) {
            close()
            throw e
        }
    }

    /** Переключить группу. Ядро дополнительно проверяет членство выбранного сервера. */
    fun select(group: String, outbound: String) = client.selectOutbound(group, outbound)

    /** Прекратить выдачу сообщений перед выключением ядра. */
    override fun close() {
        meter.close()
        runCatching { client.disconnect() }
    }
}
