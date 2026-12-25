// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.util.Locale

/**
 * Строка предварительной проверки с безопасной подписью вместо исходной ссылки.
 *
 * @property name Видимое имя.
 * @property server Проверенные параметры или отсутствие совместимости.
 * @property country Код страны из метаданных или названия.
 * @property externalId Ключ провайдера при наличии.
 * @property reason Пояснение пропуска без параметров подключения.
 * @property damaged Признак неполного ответа, при котором нельзя подтверждать удаление.
 */
internal class ImportItem
private constructor(
    val name: String,
    val server: ServerSpec?,
    val country: String?,
    val externalId: String?,
    val reason: String?,
    val damaged: Boolean,
) {
    companion object {
        /** Допустимые коды стран и территорий. */
        private val codes by lazy { Locale.getISOCountries().toSet() + "XK" }

        /** Названия в начале метки сервера от длинных к коротким. */
        private val labels by lazy {
            codes
                .flatMap { code ->
                    val place = Locale.forLanguageTag("und-$code")
                    listOf(
                        place.getDisplayCountry(Locale.forLanguageTag("ru")) to code,
                        place.getDisplayCountry(Locale.ENGLISH) to code,
                    )
                }
                .filter { it.first.isNotBlank() }
                .sortedByDescending { it.first.length }
        }

        /** Найти страну без стороннего поиска IP. */
        private fun country(name: String, hint: String?): String? {
            hint
                ?.uppercase()
                ?.takeIf { it in codes }
                ?.let {
                    return it
                }
            for (i in 0 until name.length - 3) {
                val a = name.codePointAt(i) - 0x1f1e6
                val b = name.codePointAt(i + 2) - 0x1f1e6
                if (a in 0..25 && b in 0..25) {
                    val code = ('A' + a).toString() + ('A' + b)
                    if (code in codes) return code
                }
            }
            val prefix = Regex("""^\[?([A-Z]{2})(?:\]|$|[\s_·-])""").find(name)?.groupValues?.get(1)
            if (prefix in codes) return prefix
            return labels
                .firstOrNull { (label, _) ->
                    name.startsWith(label, true) && name.getOrNull(label.length)?.isLetter() != true
                }
                ?.second
        }

        /** Заменить содержащие секреты названия безопасным описанием. */
        fun create(
            label: String?,
            hint: String?,
            external: String?,
            spec: ServerSpec?,
            reason: String? = null,
            damaged: Boolean = false,
        ): ImportItem {
            val name =
                label
                    .orEmpty()
                    .trim()
                    .takeIf { n ->
                        n.length <= 128 &&
                            isSafeText(n) &&
                            !Regex("(?i)://|@|[?&#=]|[a-z0-9_-]{28,}").containsMatchIn(n) &&
                            listOfNotNull(
                                    spec?.password,
                                    spec?.username,
                                    spec?.obfsPassword,
                                    spec?.shortId,
                                    spec?.publicKey,
                                )
                                .none { it.length >= 4 && it in n }
                    }
                    .orEmpty()
            val code = country(name, hint)
            val key = external?.takeUnless { it.isBlank() }
            key?.let { checkLabel(it, 256) }
            val display =
                name.ifBlank {
                    code?.let {
                        Locale.forLanguageTag("und-$it")
                            .getDisplayCountry(Locale.forLanguageTag("ru"))
                    } ?: spec?.description ?: "Запись"
                }
            return ImportItem(display, spec, code, key, reason, damaged)
        }
    }

    /** Показывать только безопасное имя. */
    override fun toString() = name
}
