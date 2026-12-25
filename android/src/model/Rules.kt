// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray

/**
 * Набор маршрутов для всех профилей.
 *
 * @property defaultProxy Проксирование по умолчанию.
 * @property items Правила в порядке редактора.
 */
data class Rules(val defaultProxy: Boolean = true, val items: List<Rule> = emptyList()) {
    companion object {
        /** Общий лимит правил обоих направлений. */
        const val LIMIT = 128
    }

    init {
        require(items.size <= LIMIT && items.distinctBy { it.key }.size == items.size)
    }

    /** Количество правил Windows без соответствующего приложения Android. */
    val unresolvedCount
        get() = items.count { it.kind == "windows" }

    /** Активные правила для пакетов Android. */
    val applications
        get() = items.filter { it.kind == "android" }

    /**
     * Подготовить маршруты для записи.
     *
     * @return Режим по умолчанию и упорядоченные правила.
     */
    fun json() = obj("defaultProxy" to defaultProxy, "items" to JSONArray(items.map { it.json() }))

    /**
     * Подготовить замену правила и определить необходимость подтверждения.
     *
     * @param rule Новое правило.
     * @param previous Заменяемое правило при выборе другого приложения.
     * @return Снимок предлагаемых изменений.
     */
    internal fun change(rule: Rule, previous: Rule? = null): RuleChange {
        val existing = items.firstOrNull { it.key == rule.key && it != previous }
        val remaining = items.filterNot { it == previous || it == existing }
        return RuleChange(
            copy(items = remaining + rule),
            changesRoute = existing != null && existing.proxy != rule.proxy,
        )
    }
}

/** Соответствие исполняемых файлов Windows пакетам Android. */
private val knownApps =
    mapOf(
        "chrome.exe" to "com.android.chrome",
        "telegram.exe" to "org.telegram.messenger",
        "discord.exe" to "com.discord",
        "msedge.exe" to "com.microsoft.emmx",
        "firefox.exe" to "org.mozilla.firefox",
        "brave.exe" to "com.brave.browser",
        "whatsapp.exe" to "com.whatsapp",
        "spotify.exe" to "com.spotify.music",
        "opera.exe" to "com.opera.browser",
        "zoom.exe" to "us.zoom.videomeetings",
        "steam.exe" to "com.valvesoftware.android.steam.community",
        "signal.exe" to "org.thoughtcrime.securesms",
        "slack.exe" to "com.Slack",
        "teams.exe" to "com.microsoft.teams",
    )

/** Предложить известный пакет Android для имени программы Windows. */
internal fun suggestedPackage(executable: String): String? = knownApps[executable.lowercase()]

/**
 * Сопоставить импортированные программы с установленными приложениями.
 *
 * @param installed Доступные на телефоне имена пакетов.
 * @return План с сохранением ручных привязок и нераспознанных правил.
 */
fun Rules.mapped(installed: Set<String>): Rules {
    val used = applications.mapTo(mutableSetOf()) { it.name }
    return copy(
        items =
            items.map { rule ->
                if (rule.kind != "windows") return@map rule
                val pkg = suggestedPackage(rule.name)
                if (pkg != null && pkg in installed && used.add(pkg))
                    Rule("android", pkg, rule.proxy)
                else rule
            }
    )
}
