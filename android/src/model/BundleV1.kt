// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray
import org.json.JSONObject

/**
 * Прочитать строку без преобразования других типов.
 *
 * @param key Имя поля.
 * @return Строковое значение поля.
 */
private fun JSONObject.str(key: String) = get(key) as String

/**
 * Прочитать логическое значение без преобразования текста.
 *
 * @param key Имя поля.
 * @return Значение поля.
 */
private fun JSONObject.flag(key: String) = get(key) as Boolean

/**
 * Проверить размер массива и разобрать записи.
 *
 * @param T Тип одной записи.
 * @param limit Предельное число записей.
 * @param read Преобразование объекта JSON.
 * @return Записи в порядке исходного массива.
 */
private fun <T> JSONArray.readItems(limit: Int, read: JSONObject.() -> T): List<T> {
    require(length() <= limit)
    return List(length()) { getJSONObject(it).read() }
}

/**
 * Набор профилей и маршрутов формата RP1.
 *
 * @property profiles Профили в порядке выбора.
 * @property rules Передаваемые правила или null для сохранения правил телефона.
 * @property active Индекс выбранного профиля.
 */
data class BundleV1(
    val profiles: List<Profile> = emptyList(),
    val rules: Rules? = null,
    val active: Int = 0,
) {
    init {
        require(
            profiles.size <= PROFILE_LIMIT &&
                profiles.distinctBy { it.name.lowercase() }.size == profiles.size
        )
        require(active == 0 || active in profiles.indices)
    }

    /** Выбранный профиль или null для пустого списка. */
    val activeProfile
        get() = profiles.getOrNull(active)

    /** Маршруты подключения с полным туннелем по умолчанию. */
    val effectiveRules = rules ?: Rules()

    /**
     * Сериализовать настройки с сохранением отсутствующего раздела правил.
     *
     * @return Объект JSON первой версии.
     */
    fun json() =
        obj("version" to 1, "profiles" to JSONArray(profiles.map { it.json() }), "active" to active)
            .apply { rules?.let { put("rules", it.json()) } }

    /**
     * Проверить уникальность названия без учёта регистра.
     *
     * @param name Новое название.
     * @param except Индекс редактируемого профиля.
     * @return Истина, если название занято другим профилем.
     */
    fun nameTaken(name: String, except: Int) =
        profiles.indices.any { it != except && profiles[it].name.equals(name, true) }

    /**
     * Добавить или заменить профиль и сделать его активным.
     *
     * @param index Индекс записи или −1 для добавления.
     * @param profile Новые параметры подключения.
     * @return Обновлённые настройки.
     */
    fun withProfile(index: Int, profile: Profile): BundleV1 {
        if (index < 0) return copy(profiles = profiles + profile, active = profiles.size)
        val updated = profiles.toMutableList()
        updated[index] = profile
        return copy(profiles = updated, active = index)
    }

    /**
     * Удалить профиль и скорректировать активный индекс.
     *
     * @param index Индекс удаляемого профиля.
     * @return Настройки с оставшимися профилями.
     */
    fun removeProfile(index: Int): BundleV1 {
        val nextActive =
            when {
                active > index -> active - 1
                active == index -> 0
                else -> active
            }
        return copy(
            profiles = profiles.filterIndexed { position, _ -> position != index },
            active = nextActive,
        )
    }

    /**
     * Объединить профили и применить переданные правила.
     *
     * @param incoming Проверенный пакет с компьютера.
     * @return Новый набор с уникальными названиями профилей.
     */
    fun merge(incoming: BundleV1): BundleV1 {
        val all = profiles.toMutableList()
        for (p in incoming.profiles) {
            if (p in all) continue
            var i = 2
            var name = p.name
            while (all.any { it.name.equals(name, true) }) {
                val suffix = " (" + (i++) + ")"
                name =
                    p.name.take(Profile.NAME_LIMIT - suffix.length).trimEnd {
                        it.isHighSurrogate()
                    } + suffix
            }
            all += p.copy(name = name)
        }
        return copy(profiles = all, rules = incoming.rules ?: rules)
    }

    companion object {
        /** Предельное число профилей. */
        const val PROFILE_LIMIT = 64

        /**
         * Проверить версию и разобрать сохранённый или полученный пакет.
         *
         * @param text Текст JSON.
         * @return Проверенные профили и правила.
         */
        fun read(text: String): BundleV1 {
            require(text.length <= 524288)
            val root = JSONObject(text)
            require(root.get("version") == 1)
            val profiles =
                root.getJSONArray("profiles").readItems(PROFILE_LIMIT) {
                    Profile(
                        str("name"),
                        str("scheme"),
                        server(str("host")),
                        get("port") as Int,
                        str("username"),
                        str("password"),
                    )
                }
            val rules =
                if (root.has("rules"))
                    with(root.getJSONObject("rules")) {
                        val items =
                            getJSONArray("items").readItems(Rules.LIMIT) {
                                Rule(str("kind"), str("name"), flag("proxy"))
                            }
                        Rules(flag("defaultProxy"), items)
                    }
                else null
            return BundleV1(profiles, rules, root.optInt("active", 0))
        }
    }
}
