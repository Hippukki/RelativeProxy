// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.text.TextUtils
import android.view.Gravity

/** Цвет предупреждения в журнале. */
private const val Amber = 0xffffbf6e.toInt()

/** Цвет выделения уровня события. */
internal val Severity.accent
    get() =
        when (this) {
            Severity.INFO -> Mint
            Severity.WARNING -> Amber
            Severity.ERROR -> Rose
        }

/**
 * Подобрать заголовок события.
 *
 * @return Русская подпись или исходный код неизвестного события.
 */
internal fun LogRow.title() =
    when (event) {
        "AppStart" -> "Клиент запущен"
        "Connecting" -> "Подключение"
        "GroupStopped" -> "Маршрут остановлен"
        "TrafficWarning" -> "Достигнут порог расхода"
        "TrafficStopped" -> "Профиль остановлен по лимиту"
        "TrafficWriteFailed" -> "Статистика недоступна"
        "GroupChanged" -> "Выход маршрута изменён"
        "SubscriptionFailed" -> "Проверьте подписку"
        "SubscriptionUpdated" -> "Список серверов обновлён"
        "VpnStart" -> "Настройки VPN"
        "VpnStartFailed" -> "Ошибка подключения"
        "ConfigChecked" -> "Конфигурация проверена"
        "TunnelReady" -> "Туннель запущен"
        "NetworkChanged" -> "Смена сети"
        "NetworkLost" -> "Нет сети"
        "NetworkUpdateFailed" -> "Ошибка смены сети"
        "PermissionDenied",
        "PermissionRevoked" -> "Нет разрешения на VPN"
        "ProbeOk" -> "Проверка связи пройдена"
        "ProbeFailed" -> "Связь не подтверждена"
        "Traffic" -> "Статистика соединений"
        "Stopped" -> "Отключено"
        "HttpStatus" -> "Ответ прокси  ·  " + field("code")
        "Timeout" -> "Время ожидания истекло"
        "Reset",
        "Aborted" -> "Соединение прервано"
        "BrokenPipe",
        "Closed" -> "Соединение закрыто"
        "Unreachable" -> "Адрес недоступен"
        "Refused" -> "Соединение отклонено"
        "Certificate" -> "Ошибка сертификата"
        "DnsFailure" -> "Ошибка DNS"
        "TlsHandshake" -> "Ошибка согласования TLS"
        "MissingDnsMapping" -> "Адрес устарел"
        "EngineMessage",
        "Failed" -> "Событие сетевого модуля"
        "RouteRejected" -> "Блокировка по правилу"
        "MeterDisconnected",
        "MeterStartFailed" -> "Счётчики недоступны"
        "VaultWriteFailed",
        "VaultReadFailed" -> "Ошибка хранилища"
        "ImportComplete" -> "Импорт завершён"
        "ImportFailed",
        "ImportRejected" -> "Ошибка импорта"
        "LatencyUnavailable" -> "Пинг недоступен"
        "LogOverflow",
        "LogReadFailed" -> "Журнал неполный"
        else -> event
    }

/**
 * Составить пояснение к строке журнала.
 *
 * @return Данные соединения, показатели проверки или идентификатор сеанса.
 */
private fun LogRow.detail(): String {
    localDetail?.let {
        return it
    }
    val endpoint = field("domain") ?: field("target")
    val route =
        when (field("route")) {
            "proxy" -> "Прокси"
            "vpn" -> "VPN"
            "direct" -> "Напрямую"
            else -> null
        }
    return when (event) {
        "AppStart" -> "Версия " + field("version") + "  ·  Android API " + field("api")
        "VpnStart" -> "Сайтов " + field("domains") + "  ·  Приложений " + field("apps")
        "Traffic" ->
            field("vpnAttempts")?.let { "VPN " + it + "  ·  " }.orEmpty() +
                "Прокси " +
                field("proxyAttempts") +
                "  ·  Напрямую " +
                field("directAttempts") +
                "  ·  Со сбоями " +
                field("affectedFlows")
        "NetworkChanged" -> field("type").orEmpty()
        "ProbeOk",
        "ProbeFailed" ->
            field("ms") +
                " мс  ·  Успешно " +
                field("probesOk") +
                "  ·  Сбоев " +
                field("probesFailed")
        else ->
            listOfNotNull(
                    endpoint,
                    route,
                    field("network")?.uppercase(),
                    field("query"),
                    field("age"),
                    field("cause"),
                )
                .joinToString("  ·  ")
                .ifEmpty { "Сеанс  ·  $session" }
    }
}

/**
 * Представление события с отметкой времени и уровня.
 *
 * @param context Контекст списка событий.
 */
internal class EventView(context: Context) {
    /** Корневой контейнер переиспользуемой строки. */
    val root =
        context.column().apply {
            setPadding(context.dp(4), context.dp(12), context.dp(4), context.dp(12))
            tag = this@EventView
        }

    /** Строка уровня события и времени. */
    private val header = root.add(context.row())

    /** Метка важности. */
    private val badge =
        header.add(context.label("", 11, Text, true), context.dp(80), context.dp(23))

    /** Отметка времени UTC. */
    private val time = header.add(context.label("", 12, Hint), 0, left = 10, weight = 1f)

    /** Заголовок события. */
    private val title = root.add(context.label("", 15, Text, true), top = 6)

    /** Краткое пояснение. */
    private val description = root.add(context.label("", 13, Soft), top = 2)

    init {
        badge.gravity = Gravity.CENTER
        time.gravity = Gravity.END
        description.maxLines = 2
        description.ellipsize = TextUtils.TruncateAt.END
    }

    /**
     * Обновить содержимое строки.
     *
     * @param record Событие выбранного уровня.
     */
    fun bind(record: LogRow) {
        val color = record.level.accent
        badge.background = root.context.shape((color and 0xffffff) or 0x21000000, 7, 0)
        badge.setTextColor(color)
        badge.text = record.level.name
        time.text = record.utc.substring(11, 23)
        title.text = record.title()
        description.text = record.detail()
    }
}
