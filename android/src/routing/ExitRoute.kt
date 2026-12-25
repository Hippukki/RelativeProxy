// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/** Разрешённые серверы и условия одного скомпилированного маршрута. */
internal data class ExitRoute(
    val id: String,
    val servers: List<String>,
    val allowDirect: Boolean = false,
    val domains: List<String> = emptyList(),
    val applications: List<String> = emptyList(),
    val alwaysDirect: Boolean = false,
) {
    val tag
        get() = "via-$id"

    val directOnly
        get() = allowDirect && servers.isEmpty()

    init {
        require(validTag(id) && servers.all(::validTag) && servers.distinct().size == servers.size)
        require(domains.all { domain(it) == it })
        applications.forEach { Rule("android", it, false) }
        require(!alwaysDirect || directOnly && domains.isEmpty())
        require(id != DEFAULT || domains.isEmpty() && applications.isEmpty() && !alwaysDirect)
    }

    companion object {
        const val DEFAULT = "default"
        const val DIRECT = "direct"
        const val BLOCK = "stopped"
        private val token = Regex("[a-z0-9_-]{1,64}")

        /** Ограничить метки внутренними идентификаторами. */
        fun validTag(id: String) = token.matches(id)
    }
}
