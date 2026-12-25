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
 * @property selections Подтверждённое назначение каждого маршрута или метка остановки.
 * @property checks Последнее измерение по каждому выходу.
 * @property capped Профили, фактически закрытые ограничителем.
 */
internal data class Status(
    val running: Boolean = false,
    val title: String = "Отключено",
    val ip: String = "—",
    val countryCode: String? = null,
    val delay: String = "—",
    val detail: String = "",
    val selections: Map<String, String> = emptyMap(),
    val checks: Map<String, ExitReading> = emptyMap(),
    val capped: Set<String> = emptySet(),
) {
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
