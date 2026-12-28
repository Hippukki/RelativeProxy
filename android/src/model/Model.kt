// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.net.IDN
import java.net.InetAddress
import java.net.URI
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap
import org.json.JSONObject

/**
 * Собрать объект JSON из пар ключей и значений.
 *
 * @param pairs Имена полей и их значения.
 * @return Заполненный объект JSON.
 */
internal fun obj(vararg pairs: Pair<String, Any>): JSONObject =
    JSONObject().apply { for ((key, value) in pairs) put(key, value) }

/**
 * Проверить отсутствие управляющих и форматирующих символов.
 *
 * @param text Проверяемая строка.
 * @return Истина для допустимого текста.
 */
internal fun isSafeText(text: String) = text.none {
    it.isISOControl() || it.category == CharCategory.FORMAT
}

/** Один справочник для подписок, результатов проб и поиска. Включает Косово, как и Desktop. */
internal val countryCodes by lazy { Locale.getISOCountries().toSet() + "XK" }

private val countryNames = ConcurrentHashMap<String, String>()

/**
 * Вернуть локализованное название известной страны. Неизвестный код не подменяем страной
 * устройства.
 */
internal fun countryName(code: String?): String? {
    if (code == null || code !in countryCodes) return null
    return countryNames
        .computeIfAbsent(code) {
            Locale.forLanguageTag("und-$it").getDisplayCountry(Locale.forLanguageTag("ru"))
        }
        .takeIf { it.isNotBlank() }
}

/** Шаблон одной метки DNS в ASCII. */
private val label = Regex("[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?")

/**
 * Нормализовать доменное имя.
 *
 * @param input Имя, ссылка или маска с начальной звёздочкой.
 * @param site Применять ограничения доменных правил сайтов.
 * @return Имя в ASCII в нижнем регистре.
 */
fun domain(input: String, site: Boolean = true): String {
    var raw = input.trim()
    if (site && (raw.startsWith("https://", true) || raw.startsWith("http://", true))) {
        val uri = URI(raw)
        raw = uri.rawAuthority ?: error("Домен")
        require('@' !in raw)
        raw = raw.substringBefore(':')
    }
    if (site) raw = raw.removePrefix("*.").removeSuffix(".")
    require(isSafeText(raw) && raw.length in 1..253)
    val d = IDN.toASCII(raw, IDN.USE_STD3_ASCII_RULES).lowercase()
    require(
        d.length <= 253 &&
            d.split('.').all(label::matches) &&
            d != "localhost" &&
            !d.endsWith(".localhost")
    )
    require(!site || ('.' in d && !d.substringAfterLast('.').all(Char::isDigit)))
    return d
}

/**
 * Проверить допустимость адреса прокси или внешнего выхода.
 *
 * @param address Адрес для проверки.
 * @return Истина для адреса вне исключённых диапазонов.
 */
fun legalIp(address: InetAddress): Boolean {
    val h = address.hostAddress.orEmpty().lowercase()
    val first = address.address.first().toInt() and 255
    return !(address.isAnyLocalAddress ||
        address.isLoopbackAddress ||
        address.isLinkLocalAddress ||
        address.isMulticastAddress ||
        address.address.size == 4 && (first == 0 || first >= 224) ||
        h.startsWith("172.30.217.") ||
        h.startsWith("fd8a:f279:64be:"))
}

/**
 * Привести адрес прокси к форме для подключения.
 *
 * @param input Имя сервера или IP-адрес.
 * @return Нормализованный адрес без протокола и порта.
 */
fun server(input: String): String {
    val raw = input.trim().removeSurrounding("[", "]")
    if (':' in raw || raw.all { it in '0'..'9' || it == '.' }) {
        require(raw.isNotEmpty() && raw.matches(Regex("[a-fA-F0-9:.]{1,45}")))
        val ip = InetAddress.getByName(raw)
        require(legalIp(ip) && (':' in raw || ip.hostAddress == raw))
        return ip.hostAddress!!
    }
    return domain(raw, false)
}
