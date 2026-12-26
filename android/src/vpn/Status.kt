// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.util.Locale

/**
 * Состояние VPN для главного экрана и системных уведомлений.
 *
 * @property running Признак работающей службы.
 * @property title Название этапа подключения.
 * @property ip Адрес выхода.
 * @property countryCode Двухбуквенный код страны выхода или null до получения данных.
 * @property delay Отображаемая задержка.
 * @property detail Пояснение к ошибке.
 * @property decisions Подтверждённые решения по ключам групп, включая причины остановки.
 * @property revision Версия применённых правил, которым принадлежат решения.
 * @property checks Последнее измерение по каждому выходу.
 * @property capped Профили, фактически закрытые ограничителем.
 * @property unavailable Профили, для которых остановка вызвана ошибкой учёта.
 * @property originCountry Код страны разовой проверки для глобуса без прямого маршрута.
 * @property lockdown Состояние блокировки соединений вне VPN или отсутствие подтверждения.
 * @property inactiveExclusions Имена пакетов, не найденных при создании VPN.
 */
internal data class Status(
    val running: Boolean = false,
    val title: String = "Отключено",
    val ip: String = "—",
    val countryCode: String? = null,
    val delay: String = "—",
    val detail: String = "",
    val decisions: Map<String, RouteDecision> = emptyMap(),
    val revision: String? = null,
    val checks: Map<String, ExitReading> = emptyMap(),
    val capped: Set<String> = emptySet(),
    val unavailable: Set<String> = emptySet(),
    val lockdown: Boolean? = null,
    val inactiveExclusions: Set<String> = emptySet(),
    val originCountry: String? = null,
) {
    /**
     * Подпись недоступного пакета в списке серверов. Сбой хранилища не означает нулевой остаток.
     */
    fun restriction(id: String): String? =
        when (id) {
            in unavailable -> "Сбой учёта"
            in capped -> "Лимит"
            else -> null
        }

    /** Представление для списка правил и счётчика работающих выходов. */
    val selections = decisions.mapValues { it.value.selected }

    /** До подтверждения или при смене конфигурации не обещать выход из другого сеанса. */
    fun decisionFor(settings: ClientSettings, id: String): RouteDecision? =
        if (running && settings.revision == revision) decisions[id] else null

    /** Только выходы с успешной пробой. Общий выход нескольких групп считается один раз. */
    val confirmedExits: Int
        get() =
            selections.values.distinct().count {
                it != ExitRoute.BLOCK && checks[it]?.available == true
            }

    /** Объяснить последствия системного исключения отдельно от выбора прямого выхода. */
    fun exclusionNotice(): String =
        when {
            lockdown == true ->
                "Блокировка соединений без VPN включена. Исключённые приложения могут потерять доступ к сети."
            lockdown == false ->
                "Системная блокировка выключена. Исключённые приложения используют обычную сеть вне VPN."
            else ->
                "Если Android блокирует соединения без VPN, исключённые приложения могут потерять доступ к сети."
        }

    /** Название для экранного диктора. Справочник Desktop также включает Косово (XK). */
    val country =
        countryCode
            ?.takeIf { it == "XK" || it in Locale.getISOCountries() }
            ?.let {
                Locale.forLanguageTag("und-$it").getDisplayCountry(Locale.forLanguageTag("ru"))
            }
            ?.takeIf { it.isNotBlank() }

    /** Собрать флаг из двух региональных индикаторов Unicode и добавить название страны. */
    val countryWithFlag =
        if (countryCode == null || country == null) "—"
        else
            buildString {
                for (letter in countryCode) appendCodePoint(0x1F1E6 + (letter - 'A'))
                append('\u00a0')
                append(country)
            }
}
