// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

private val shortTime = DateTimeFormatter.ofPattern("dd.MM · HH:mm:ss", Locale.ROOT)
private val preciseTime = DateTimeFormatter.ofPattern("dd.MM.yyyy HH:mm:ss.SSS O", Locale.ROOT)

/** Пересчитать момент события с учётом часового пояса устройства и смещения на эту дату. */
internal fun LogRow.localTime(zone: ZoneId, precise: Boolean = false): String =
    runCatching {
        val moment = Instant.parse(utc.replace(' ', 'T')).atZone(zone)
        (if (precise) preciseTime else shortTime).format(moment)
    }.getOrDefault(utc)

/** Использовать только этапы, которые зафиксировали служба VPN и сетевой модуль. */
private fun LogRow.stage() =
    when (field("phase")) {
        "resolve" -> "Запрос DNS"
        "open" -> "Установка соединения"
        "download" -> "Получение данных"
        "upload" -> "Отправка данных"
        "read" -> "Чтение из сети"
        "write" -> "Запись в сеть"
        "transfer" -> "Передача данных"
        "setup" -> "Подготовка соединения"
        "profile" -> "Чтение профиля"
        "permission" -> "Проверка разрешения VPN"
        "engine" -> "Запуск сетевого модуля"
        "interface" -> "Создание интерфейса VPN"
        else -> null
    }

/** Показать безопасную категорию исключения, без исходного текста ошибки. */
private fun LogRow.reason() =
    when (field("cause")) {
        "Dns" -> "Не удалось определить адрес"
        "Timeout" -> "Время ожидания истекло"
        "Connect" -> "Не удалось установить соединение"
        "Tls" -> "Ошибка TLS"
        "IO" -> "Ошибка ввода-вывода"
        "Permission" -> "Нет разрешения"
        "NativeLibrary" -> "Не удалось загрузить библиотеку"
        "InvalidInput" -> "Некорректные данные"
        "InvalidState" -> "Недопустимое состояние"
        else -> null
    }

/** Человекочитаемое направление без предположений о выбранном профиле. */
private fun LogRow.direction() =
    when (field("route")) {
        "proxy" -> "Прокси"
        "vpn" -> "VPN"
        "direct" -> "Напрямую"
        else -> null
    }

/** Тип базовой сети при переподключении. */
private fun LogRow.connectionType() =
    when (field("type")) {
        "wifi" -> "Wi-Fi"
        "cellular" -> "Мобильная сеть"
        "ethernet" -> "Ethernet"
        "offline" -> "Нет сети"
        "other" -> "Другая сеть"
        else -> null
    }

/** Показать важные данные в строке. Идентификаторы остаются в технических подробностях. */
internal fun LogRow.summary(): String {
    localDetail?.takeIf { it.isNotBlank() }?.let { return it }
    val parts =
        when (event) {
            "AppStart" -> listOf(field("version")?.let { "Версия $it" }, field("api")?.let { "Android API $it" })
            "VpnStart" -> listOf(field("domains")?.let { "Сайты · $it" }, field("apps")?.let { "Приложения · $it" })
            "Traffic" -> listOf(
                field("vpnAttempts")?.let { "VPN $it" },
                field("proxyAttempts")?.let { "Прокси $it" },
                field("directAttempts")?.let { "Напрямую $it" },
                field("affectedFlows")?.let { "Со сбоями $it" },
            )
            "TrafficWarning" -> listOf(field("code")?.let { "Потрачено не менее $it% пакета" })
            "ProbeOk", "ProbeFailed", "TunnelReady" ->
                listOf(field("ms")?.let { "$it мс" }, reason())
            else -> listOf(
                field("domain") ?: field("target") ?: field("inbound"),
                stage(), reason(), direction(), connectionType(), field("network")?.uppercase(),
            )
        }
    return parts.filterNotNull().joinToString("  ·  ")
}

/** Не выводить недоступные сведения и не повторять одинаковые адреса источника и назначения. */
internal fun LogRow.properties(): List<Pair<String, String>> = buildList {
    stage()?.let { add("Этап" to it) }
    reason()?.let { add("Причина" to it) }
    field("domain")?.let { add("Домен" to it) }
    field("query")?.let { add("Запрос DNS" to it) }
    field("target")?.let { add("Назначение" to it) }
    field("inbound")?.takeUnless { it == field("target") }?.let { add("Вход в VPN" to it) }
    direction()?.let { add("Маршрут" to it) }
    connectionType()?.let { add("Сеть" to it) }
    field("network")?.let { add("Транспорт" to it.uppercase()) }
    field("age")?.let { add("Возраст соединения" to it) }
    field("ms")?.let { add("Длительность" to "$it мс") }
    field("probesOk")?.let { add("Успешные проверки" to it) }
    field("probesFailed")?.let { add("Неудачные проверки" to it) }
    field("next_ms")?.let { add("До следующей проверки" to "$it мс") }
    field("downBytes")?.toLongOrNull()?.let { add("Получено" to TrafficDates.format(it)) }
    field("upBytes")?.toLongOrNull()?.let { add("Отправлено" to TrafficDates.format(it)) }
    field("affectedFlows")?.let { add("Соединения со сбоями" to it) }
    field("openErrors")?.let { add("Ошибки подключения" to it) }
    field("streamErrors")?.let { add("Ошибки передачи" to it) }
    field("timeouts")?.let { add("Тайм-ауты" to it) }
    field("httpErrors")?.let { add("Ошибки HTTP" to it) }
}

/** Русские подписи уровней, независимые от формата файла журнала. */
internal val Severity.label: String
    get() = when (this) {
        Severity.INFO -> "Информация"
        Severity.WARNING -> "Предупреждение"
        Severity.ERROR -> "Ошибка"
    }
