// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Разрешённые серверы и условия одного скомпилированного маршрута.
 *
 * @property id Постоянный идентификатор маршрута.
 * @property servers Ключи разрешённых профилей с учётом явного резерва.
 * @property allowDirect Признак разрешённого прямого выхода для этого маршрута.
 * @property full Точные DNS-имена, не распространяющиеся на поддомены.
 * @property domains Нормализованные домены вместе с поддоменами.
 * @property applications Идентификаторы установленных пакетов Android.
 * @property alwaysDirect Признак исключения приложения с приоритетом выше доменов.
 * @property legacyFallback Применять старое правило неизвестного приложения.
 */
internal data class ExitRoute(
    val id: String,
    val servers: List<String>,
    val allowDirect: Boolean = false,
    val domains: List<String> = emptyList(),
    val applications: List<String> = emptyList(),
    val alwaysDirect: Boolean = false,
    val legacyFallback: Boolean = false,
    val full: List<String> = emptyList(),
) {
    /** Метка селектора маршрута в сетевом ядре. */
    val tag
        get() = ROUTE_PREFIX + id

    /** Признак маршрута, которому доступен только прямой выход. */
    val directOnly
        get() = allowDirect && servers.isEmpty()

    init {
        require(
            validTag(id) && servers.all(::validProfile) && servers.distinct().size == servers.size
        )
        require(domains.all(V2FlyRelease::validHost) && full.all(V2FlyRelease::validHost))
        applications.forEach { Rule("android", it, false) }
        require(!alwaysDirect || directOnly && domains.isEmpty() && full.isEmpty())
        require(
            id != DEFAULT ||
                domains.isEmpty() && full.isEmpty() && applications.isEmpty() && !alwaysDirect
        )
    }

    companion object {
        /** Идентификатор маршрута остальных соединений. */
        const val DEFAULT = "default"
        /** Метка прямого выхода. */
        const val DIRECT = "direct"
        /** Метка остановки соединений. */
        const val BLOCK = "stopped"
        /** Префикс селектора группы в цепочке соединения. */
        const val ROUTE_PREFIX = "via-"

        /** Префикс конечного выхода, на который списывается трафик. */
        const val OUTBOUND_PREFIX = "out-"

        /** Допустимый алфавит и длина метки выхода. */
        private val token = Regex("[a-z0-9_-]{1,64}")

        /** Ограничить метки внутренними идентификаторами. */
        fun validTag(id: String) = token.matches(id)

        /** Исключить совпадение ключа профиля со встроенными метками. */
        fun validProfile(id: String) = id != DIRECT && id != BLOCK && id != DEFAULT && validTag(id)

        /** Получить метку общего ограничителя профиля либо встроенного выхода. */
        fun selectionTag(id: String) = if (id == DIRECT || id == BLOCK) id else "cap-$id"
    }
}
