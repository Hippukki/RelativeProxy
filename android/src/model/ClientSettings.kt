// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray
import org.json.JSONObject

/**
 * Снимок настроек устройства с постоянными ключами, независимыми от позиции и названия.
 *
 * @property revision Версия для обнаружения устаревшего черновика.
 * @property activeId Выбор сервера до переноса старых правил.
 * @property single Режим одного подключения до переноса старых правил.
 * @property connections Все подключения, включая узлы подписок.
 * @property subscriptions Источники и последние данные провайдеров.
 * @property pools Повторно используемые списки разрешённых серверов.
 * @property groups Правила сайтов, сервисов и приложений.
 * @property rest Направление остального трафика.
 * @property limits Ограничения на профиль без истории байтов.
 * @property excludedApps Приложения, исключённые из системного VPN.
 * @property previousCatalog Снимок для локального отката без замены других настроек.
 * @property catalog Принятая версия каталога при наличии локального обновления.
 */
internal data class ClientSettings(
    val revision: String = newId(),
    val activeId: String? = null,
    val single: Boolean = false,
    val connections: List<ConnectionRecord> = emptyList(),
    val subscriptions: List<SubscriptionRecord> = emptyList(),
    val pools: List<ServerPool> = emptyList(),
    val groups: List<RouteGroup> = emptyList(),
    val rest: RouteGroup = RouteGroup.rest(false),
    val limits: List<TrafficLimit> = emptyList(),
    val excludedApps: List<String> = emptyList(),
    val catalog: String? = null,
    val previousCatalog: String? = null,
) {
    /** Ручные профили в порядке списка пользователя. */
    val manual
        get() = connections.filter { it.manual }

    /** Профили для совместимости с RP1. */
    val profiles
        get() = manual.map { it.server.profile(it.name) }

    /** Индекс в старом редакторе или −1 при отсутствии выбранной записи. */
    val active
        get() = manual.indexOfFirst { it.id == activeId }

    /** Текущее подключение независимо от его типа. */
    val current
        get() = connections.find { it.id == activeId }

    /** Выбранный ручной профиль для предыдущего сценария подключения. */
    val activeProfile
        get() = current?.takeIf { it.manual }?.let { it.server.profile(it.name) }

    /** Все группы для вычисления последствий действия, включая общий маршрут. */
    val allGroups
        get() = groups + rest

    /** Правила прежних двух списков без новых назначений, приостановки и резервов. */
    val legacyRoutes
        get() =
            !single &&
                groups.sumOf { it.items.size } <= Rules.LIMIT &&
                groups.all {
                    it.id == "v1-proxy" && it.target == "active" ||
                        it.id == "v1-direct" && it.target == "direct"
                } &&
                allGroups.all {
                    !it.paused &&
                        !it.alwaysDirect &&
                        it.failure == "stop" &&
                        (it.target == "active" || it.target == "direct") &&
                        it.items.all { item ->
                            item.kind == "domain" ||
                                item.kind == "windows" ||
                                item.kind == "android"
                        }
                }

    init {
        checkId(revision)
        activeId?.let(::checkId)
        require(
            connections.size <= MAX_CONNECTIONS &&
                connections.distinctBy { it.id }.size == connections.size
        )
        val local = manual
        require(
            local.distinctBy { it.slot }.size == local.size &&
                local.distinctBy { it.name.lowercase() }.size == local.size
        )
        require(
            subscriptions.size <= 128 &&
                subscriptions.distinctBy { it.id }.size == subscriptions.size
        )
        val sourceIds = subscriptions.map { it.id }.toSet()
        require(connections.all { it.source == null || it.source in sourceIds })
        require(pools.size <= MAX_GROUPS && pools.distinctBy { it.id }.size == pools.size)
        require(rest.id == ExitRoute.DEFAULT && groups.none { it.id == ExitRoute.DEFAULT })
        require(
            groups.size <= MAX_GROUPS &&
                groups.distinctBy { it.id }.size == groups.size &&
                groups.sumOf { it.items.size } <= MAX_RULES
        )
        require(
            limits.size <= MAX_CONNECTIONS && limits.distinctBy { it.profile }.size == limits.size
        )
        require(excludedApps.size <= MAX_RULES && excludedApps.distinct().size == excludedApps.size)
        excludedApps.forEach { RouteMember("android", it) }
        require(catalog == null || catalog.length <= ServiceCatalog.MAX_BYTES)
        require(previousCatalog == null || previousCatalog.length <= ServiceCatalog.MAX_BYTES)
    }

    /** Вернуть прежний набор правил, только если он представляет все назначения. */
    val effectiveRules: Rules
        get() {
            require(
                allGroups.all {
                    !it.alwaysDirect &&
                        it.failure == "stop" &&
                        !it.paused &&
                        it.target in setOf("direct", "active") &&
                        it.items.all { item ->
                            item.kind == "domain" ||
                                item.kind == "windows" ||
                                item.kind == "android"
                        }
                }
            )
            return Rules(
                rest.target == "active",
                groups.flatMap { group ->
                    group.items.map { Rule(it.kind, it.name, group.target == "active") }
                },
            )
        }

    /** Заменить старые правила только при явном сохранении или подтверждении импорта. */
    fun withRules(rules: Rules): ClientSettings {
        val converted =
            rules.items
                .groupBy { it.proxy }
                .map { (proxy, items) ->
                    RouteGroup(
                        if (proxy) "Через прокси" else "Напрямую",
                        items.map { RouteMember(it.kind, it.name) },
                        if (proxy) "v1-proxy" else "v1-direct",
                        if (proxy) "active" else "direct",
                    )
                }
        return copy(groups = converted, rest = RouteGroup.rest(rules.defaultProxy))
    }

    /** Проверить уникальность названия ручного профиля при редактировании. */
    fun nameTaken(name: String, except: Int) =
        manual.withIndex().any { it.index != except && it.value.name.equals(name, true) }

    /**
     * Найти удалённые и заменённые серверы. Названия и избранное не влияют на результат проверки.
     *
     * @param next Следующая подтверждённая конфигурация.
     * @return Старые ключи без прежних параметров подключения и доступа.
     */
    fun replacedServers(next: ClientSettings): Set<String> {
        if (connections === next.connections) return emptySet()
        val servers = next.connections.associate { it.id to it.server }
        return connections.mapNotNullTo(mutableSetOf()) { previous ->
            previous.id.takeIf { previous.server != servers[it] }
        }
    }

    /** Закрепить прежний выбор за каждым маршрутом один раз при чтении старых данных. */
    fun bindSavedRoutes(): ClientSettings {
        if (!single && activeId == null && allGroups.none { it.target == "active" }) return this
        val selected = current
        fun bind(group: RouteGroup): RouteGroup {
            if (group.target != "active") return group
            return group.copy(
                target = "profile",
                ref = activeId ?: revision,
                paused = group.paused || selected == null,
                protectUnknownApp = group.id == "v1-proxy" && legacyRoutes,
            )
        }
        val fallback =
            when {
                single ->
                    RouteGroup.rest(true).copy(groupIcon = rest.groupIcon, groupColor = rest.groupColor)
                connections.isEmpty() && subscriptions.isEmpty() && activeId == null &&
                    groups.isEmpty() &&
                    rest.copy(groupIcon = null, groupColor = null) == RouteGroup.rest(true) ->
                        RouteGroup.rest(false).copy(groupIcon = rest.groupIcon, groupColor = rest.groupColor)
                else -> rest
            }
        return copy(
            activeId = null,
            single = false,
            groups = groups.map { group ->
                val bound = bind(group)
                if (single && !group.alwaysDirect) bound.copy(disabled = true) else bound
            },
            rest = bind(fallback),
        )
    }

    /** Есть назначение, требующее туннеля, включая правила с остановкой трафика. */
    val needsTunnel: Boolean
        get() = allGroups.any { !it.disabled && (it.target != "direct" || it.paused) }

    /** Обновить профиль на прежнем месте без изменения его ключа или назначить ключ новому. */
    fun withProfile(index: Int, profile: Profile): ClientSettings {
        val local = manual
        if (index >= 0) {
            val current = local[index]
            return copy(
                connections =
                    connections.map {
                        if (it.id == current.id)
                            it.copy(name = profile.name, server = ServerSpec(profile))
                        else it
                    },
            )
        }
        val slot =
            (1..BundleV1.PROFILE_LIMIT).first { candidate -> local.none { it.slot == candidate } }
        val record = ConnectionRecord(profile.name, ServerSpec(profile), slot = slot)
        return copy(connections = connections + record)
    }

    /** Удалить выбранную запись, не переназначая её правила следующему профилю. */
    fun removeProfile(index: Int): ClientSettings {
        val id = manual[index].id
        return copy(
            connections = connections.filterNot { it.id == id },
            activeId = activeId?.takeUnless { it == id },
        )
    }

    /**
     * Импортировать RP1 через проверенное сопоставление имён и сохранить идентификаторы телефона.
     */
    fun merge(incoming: BundleV1): ClientSettings {
        val previous = profiles
        val merged = BundleV1(previous).merge(incoming)
        var result = this
        for (profile in merged.profiles.drop(previous.size)) result =
            result.withProfile(-1, profile)
        result = result.copy(activeId = activeId ?: result.manual.firstOrNull()?.id)
        return incoming.rules?.let(result::withRules) ?: result
    }

    /** Подготовить структурированные данные для записи только в зашифрованный файл. */
    fun json() =
        obj(
                "version" to 2,
                "revision" to revision,
                "single" to single,
                "connections" to JSONArray(connections.map { it.json() }),
                "subscriptions" to JSONArray(subscriptions.map { it.json() }),
                "pools" to JSONArray(pools.map { it.json() }),
                "groups" to JSONArray(groups.map { it.json() }),
                "default" to rest.json(),
                "limits" to JSONArray(limits.map { it.json() }),
                "excludedApps" to JSONArray(excludedApps),
            )
            .put("active", activeId)
            .put("catalog", catalog)
            .put("previousCatalog", previousCatalog)

    /** Не раскрывать параметры профилей, названия сайтов и ссылки при диагностике. */
    override fun toString() = "ClientSettings(${connections.size}, ${groups.size})"

    companion object {
        /** Верхняя граница числа узлов всех источников. */
        const val MAX_CONNECTIONS = 4096
        /** Предельное число заданных пользователем условий. */
        const val MAX_RULES = 4096
        /** Максимум групп каждого вида. */
        const val MAX_GROUPS = 256
        /** Предел размера незашифрованной записи в байтах. */
        const val MAX_BYTES = 16 * 1024 * 1024

        /** Однократно перенести индексы и прямые исключения на постоянные ключи. */
        fun migrate(old: BundleV1): ClientSettings {
            val profiles =
                old.profiles.mapIndexed { index, profile ->
                    ConnectionRecord(profile.name, ServerSpec(profile), slot = index + 1)
                }
            return ClientSettings(
                    connections = profiles,
                    activeId = profiles.getOrNull(old.active)?.id,
                )
                .withRules(old.effectiveRules)
        }

        /** Проверить версию и все коллекции до применения настроек. */
        fun read(root: JSONObject): ClientSettings =
            with(root) {
                require(get("version") == 2)
                ClientSettings(
                    str("revision"),
                    nullableText("active"),
                    flag("single"),
                    getJSONArray("connections").readItems(MAX_CONNECTIONS) {
                        ConnectionRecord.read(this)
                    },
                    getJSONArray("subscriptions").readItems(128) { SubscriptionRecord.read(this) },
                    getJSONArray("pools").readItems(MAX_GROUPS) { ServerPool.read(this) },
                    getJSONArray("groups").readItems(MAX_GROUPS) { RouteGroup.read(this) },
                    RouteGroup.read(getJSONObject("default")),
                    getJSONArray("limits").readItems(MAX_CONNECTIONS) { TrafficLimit.read(this) },
                    getJSONArray("excludedApps").strings(MAX_RULES),
                    nullableText("catalog"),
                    nullableText("previousCatalog"),
                )
            }
    }
}
