// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Результат сопоставления до проверки доступности выхода.
 *
 * @property group Выбранная группа.
 * @property member Условие или отсутствие при общем маршруте.
 * @property services Сервисы одной группы с общим адресом.
 */
internal data class RuleMatch(
    val group: RouteGroup,
    val member: RouteMember? = null,
    val services: List<ServiceDefinition> = emptyList(),
) {
    /** Безусловное исключение, ручное условие или условие каталога. */
    val priority
        get() =
            when {
                group.alwaysDirect -> 3
                services.isEmpty() -> 2
                else -> 1
            }

    /** Объяснить выбор обычными словами, не раскрывая реквизиты подключения. */
    fun reason() =
        when {
            group.alwaysDirect ->
                "Для приложения включено «Всегда напрямую». Это исключение важнее сайта."
            member == null -> "Нет совпадений. Действует правило для остального трафика."
            services.isNotEmpty() ->
                (if (member.kind == "full") "Точный хост " else "") +
                    member.name +
                    " входит в набор " +
                    services.joinToString(" и ") { it.name } +
                    "."
            member.kind == "full" -> "Ручное правило только для ${member.name}."
            member.kind == "domain" || member.kind == "tld" ->
                "Сработало ручное правило для ${member.name} и поддоменов."
            else -> "Совпало приложение ${member.name}. Для сайта нет более точного правила."
        }
}
