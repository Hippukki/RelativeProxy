// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Правило маршрутизации сайта или приложения.
 *
 * @property kind Тип объекта в пакете переноса.
 * @property name Домен, пакет Android или имя файла Windows.
 * @property proxy Признак подключения через прокси.
 */
data class Rule(val kind: String, val name: String, val proxy: Boolean) {
    /** Ключ, отличающий домен от одноимённого приложения. */
    internal val key = kind to name

    init {
        require(
            when (kind) {
                "domain" -> domain(name) == name
                "android" ->
                    name.matches(Regex("[a-zA-Z][a-zA-Z0-9_]*(\\.[a-zA-Z][a-zA-Z0-9_]*)+")) &&
                        name.length <= 255 &&
                        name != "app.relativeproxy"
                "windows" ->
                    name.length in 5..255 &&
                        isSafeText(name) &&
                        name.endsWith(".exe", true) &&
                        '/' !in name &&
                        '\\' !in name
                else -> false
            }
        )
    }

    /**
     * Подготовить правило для записи.
     *
     * @return Тип, имя и направление маршрута в JSON.
     */
    fun json() = obj("name" to name, "kind" to kind, "proxy" to proxy)
}
