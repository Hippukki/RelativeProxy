// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import io.nekohasekai.libbox.*

/**
 * Приёмник статистики и журнала libbox.
 *
 * @property receive Обработчик изменений соединений при включённом подробном учёте.
 * @property onFailure Обработчик разрыва канала или ошибки обработки счётчиков.
 */
internal class Meter(
    private val receive: ((ConnectionEvents) -> Unit)? = null,
    private val onFailure: () -> Unit = {},
) : CommandClientHandler {
    /** Обработчик событий ядра текущего сеанса. */
    private val events = EngineEvents(journal)

    /** Признак штатного завершения подписки. */
    @Volatile private var closed = false

    /** Объём отправленных данных в байтах. */
    @Volatile var up = 0L

    /** Объём полученных данных в байтах. */
    @Volatile var down = 0L

    /** Записать сводку подключений и объёмы трафика. */
    fun totals() = events.totals(up, down)

    /** Завершить приём сообщений и сохранить итоговые показатели. */
    fun close() {
        closed = true
        totals()
    }

    /**
     * Обновить оба счётчика трафика.
     *
     * @param status Сводка ядра.
     */
    override fun writeStatus(status: StatusMessage) {
        up = status.uplinkTotal
        down = status.downlinkTotal
    }

    /** Принять уведомление о подключении клиента статистики. */
    override fun connected() = Unit

    /**
     * Принять уведомление об остановке статистики.
     *
     * @param reason Неиспользуемое пояснение ядра.
     */
    override fun disconnected(reason: String?) {
        if (!closed) {
            journal.warning("MeterDisconnected")
            onFailure()
        }
    }

    /** Проигнорировать запрос очистки журнала ядра. */
    override fun clearLogs() = Unit

    /**
     * Пропустить инициализацию неиспользуемых режимов Clash.
     *
     * @param modes Доступные режимы.
     * @param currentMode Текущий режим.
     */
    override fun initializeClashMode(modes: StringIterator?, currentMode: String?) = Unit

    /**
     * Пропустить смену режима Clash.
     *
     * @param mode Новое имя режима.
     */
    override fun updateClashMode(mode: String?) = Unit

    /**
     * Пропустить настройку уровня журнала ядра.
     *
     * @param level Предложенный уровень.
     */
    override fun setDefaultLogLevel(level: Int) = Unit

    /**
     * Передать события без сохранения необработанных данных ядра в журнал.
     *
     * @param batch Пакет событий.
     */
    override fun writeConnectionEvents(batch: ConnectionEvents?) {
        if (closed || batch == null) return
        try {
            receive?.invoke(batch)
        } catch (_: Exception) {
            journal.warning("TrafficReadFailed")
            onFailure()
        }
    }

    /**
     * Пропустить список групп выходов.
     *
     * @param groups Группы ядра.
     */
    override fun writeGroups(groups: OutboundGroupIterator?) = Unit

    /**
     * Пропустить список исходящих направлений.
     *
     * @param outbounds Направления ядра.
     */
    override fun writeOutbounds(outbounds: OutboundGroupItemIterator?) = Unit

    /**
     * Передать события до уровня INFO в обработчик журнала.
     *
     * @param lines Итератор строк.
     */
    override fun writeLogs(lines: LogIterator?) {
        if (closed || lines == null) return
        try {
            while (lines.hasNext() && !closed) {
                val entry = lines.next()
                val level = entry.level
                if (level in 0..4) events.observe(level, entry.message.orEmpty())
            }
        } catch (_: Exception) {
            journal.warning("LogReadFailed")
        }
    }
}
