package app.relativeproxy

import io.nekohasekai.libbox.*

/** Приёмник суммарной статистики трафика libbox. */
internal class Meter : CommandClientHandler {
    /** Объём отправленных данных в байтах. */
    @Volatile var up = 0L

    /** Объём полученных данных в байтах. */
    @Volatile var down = 0L

    /**
     * Обновить оба счётчика трафика.
     *
     * @param s Сводка ядра.
     */
    override fun writeStatus(s: StatusMessage) {
        up = s.uplinkTotal
        down = s.downlinkTotal
    }

    /** Принять уведомление о подключении клиента статистики. */
    override fun connected() = Unit

    /**
     * Принять уведомление об остановке статистики.
     *
     * @param s Неиспользуемое пояснение ядра.
     */
    override fun disconnected(s: String?) = Unit

    /** Проигнорировать запрос очистки журнала ядра. */
    override fun clearLogs() = Unit

    /**
     * Пропустить инициализацию неиспользуемых режимов Clash.
     *
     * @param m Доступные режимы.
     * @param s Текущий режим.
     */
    override fun initializeClashMode(m: StringIterator?, s: String?) = Unit

    /**
     * Пропустить смену режима Clash.
     *
     * @param s Новое имя режима.
     */
    override fun updateClashMode(s: String?) = Unit

    /**
     * Пропустить настройку уровня журнала ядра.
     *
     * @param level Предложенный уровень.
     */
    override fun setDefaultLogLevel(level: Int) = Unit

    /**
     * Пропустить события отдельных соединений.
     *
     * @param e Пакет событий.
     */
    override fun writeConnectionEvents(e: ConnectionEvents?) = Unit

    /**
     * Пропустить список групп выходов.
     *
     * @param g Группы ядра.
     */
    override fun writeGroups(g: OutboundGroupIterator?) = Unit

    /**
     * Пропустить список исходящих направлений.
     *
     * @param o Направления ядра.
     */
    override fun writeOutbounds(o: OutboundGroupItemIterator?) = Unit

    /**
     * Пропустить строки журнала ядра.
     *
     * @param l Итератор строк.
     */
    override fun writeLogs(l: LogIterator?) = Unit
}
