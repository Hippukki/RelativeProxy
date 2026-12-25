// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.util.UUID
import org.json.JSONArray
import org.json.JSONObject

/**
 * Прочитать строку без преобразования других типов.
 *
 * @param key Имя поля.
 * @return Строковое значение поля.
 */
internal fun JSONObject.str(key: String) = get(key) as String

/**
 * Прочитать логическое значение без преобразования текста.
 *
 * @param key Имя поля.
 * @return Значение поля.
 */
internal fun JSONObject.flag(key: String) = get(key) as Boolean

/**
 * Проверить размер массива и разобрать записи.
 *
 * @param T Тип одной записи.
 * @param limit Предельное число записей.
 * @param read Преобразование объекта JSON.
 * @return Записи в порядке исходного массива.
 */
internal fun <T> JSONArray.readItems(limit: Int, read: JSONObject.() -> T): List<T> {
    require(length() <= limit)
    return List(length()) { getJSONObject(it).read() }
}

/** Выдать идентификатор, не раскрывающий параметры профиля. */
internal fun newId() = UUID.randomUUID().toString().replace("-", "")

/** Проверить алфавит и длину внутреннего идентификатора. */
internal fun checkId(id: String) = require(ExitRoute.validTag(id))

/** Проверить текст названия до вывода и записи в журнал. */
internal fun checkLabel(name: String, max: Int) =
    require(name.isNotBlank() && name.length <= max && isSafeText(name))

/** Проверить двухбуквенное обозначение страны. */
internal fun isCountry(value: String) = value.matches(Regex("[A-Z]{2}"))

/** Прочитать необязательный текст без автоматического приведения чисел. */
internal fun JSONObject.nullableText(key: String) = if (isNull(key)) null else str(key)

/** Принимать для байтов и времени исключительно целые значения. */
internal fun JSONObject.integer(key: String): Long =
    when (val value = get(key)) {
        is Long -> value
        is Int -> value.toLong()
        else -> throw IllegalArgumentException("Integer")
    }

/** Отличить отсутствие значения от нуля. */
internal fun JSONObject.optionalNumber(key: String) = if (isNull(key)) null else integer(key)

/** Прочитать ограниченный список строк. */
internal fun JSONArray.strings(limit: Int): List<String> {
    require(length() <= limit)
    return List(length()) { get(it) as String }
}
