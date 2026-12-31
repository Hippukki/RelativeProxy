// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONObject

/** В настройки и RP2 попадают только ключи. Геометрия и цвета всегда берутся из комплекта. */
internal data class GroupIcon(val id: String, val name: String, val path: String)

internal data class GroupColor(val id: String, val name: String, val hex: String)

internal data class GroupStyle(val icon: GroupIcon, val color: GroupColor)

/** Два независимых параметра пользовательского оформления. */
internal data class GroupChoice(val icon: String? = null, val color: String? = null)

/** Общий с Windows и Chrome словарь. Наборы доменов V2Fly при подборе не раскрываются. */
internal class GroupStyles(data: JSONObject) {
    val icons =
        data.getJSONArray("icons")
            .readItems(256) { GroupIcon(str("id"), str("name"), str("path")) }
            .associateBy { it.id }
    val colors =
        data.getJSONArray("colors")
            .readItems(64) { GroupColor(str("id"), str("name"), str("hex")) }
            .associateBy { it.id }
    private val words = mutableMapOf<String, GroupStyle>()
    private val items = mutableMapOf<String, GroupStyle>()
    private val separator = Regex("[^\\p{L}\\p{Nd}]+")
    private val fallback = read(data.getJSONObject("fallback"))
    private val rest = read(data.getJSONObject("rest"))

    init {
        val rules = data.getJSONArray("rules")
        for (index in 0 until rules.length()) {
            val rule = rules.getJSONObject(index)
            val style = read(rule)
            for (word in rule.getJSONArray("words").strings(512)) words[word] = style
            for (item in rule.getJSONArray("items").strings(512)) items[item] = style
        }
    }

    private fun read(entry: JSONObject) =
        GroupStyle(icons.getValue(entry.str("icon")), colors.getValue(entry.str("color")))

    private fun match(value: String): GroupStyle? {
        if (value.length > 260) return null
        var key = value.trim().lowercase().trimEnd('.').removePrefix("full:").removeSuffix(".exe")
        items[key]?.let { return it }
        while ('.' in key) {
            key = key.substringAfter('.')
            if ('.' !in key) break
            items[key]?.let { return it }
        }
        return null
    }

    /** Первое знакомое слово важнее состава. При ничьей используется нейтральная группа. */
    fun automatic(name: String, members: Sequence<String>, isRest: Boolean): GroupStyle {
        if (isRest) return rest
        for (word in name.lowercase().split(separator)) words[word]?.let { return it }
        val votes = members.mapNotNull(::match).groupingBy { it }.eachCount()
        val maximum = votes.values.maxOrNull() ?: return fallback
        return votes.filterValues { it == maximum }.keys.singleOrNull() ?: fallback
    }

    /** Для неизвестного ключа из более новой версии подобрать только соответствующее поле. */
    fun resolve(auto: GroupStyle, choice: GroupChoice) =
        GroupStyle(
            choice.icon?.let(icons::get) ?: auto.icon,
            choice.color?.let(colors::get) ?: auto.color,
        )

    fun resolve(group: RouteGroup) =
        resolve(
            automatic(group.name, group.items.asSequence().map { it.name }, group.id == ExitRoute.DEFAULT),
            GroupChoice(group.groupIcon, group.groupColor),
        )
}
