// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Объединение профилей с разрешением конфликтов имён и ключей только в памяти.
 *
 * @property local Ревизия телефона до импорта.
 */
internal class TransferProfiles(private val local: ClientSettings) {
    /** Итоговые источники, включая ранее сохранённые на телефоне. */
    private val sources = local.subscriptions.toMutableList()

    /** Серверы с локальными ключами для новых и ранее известных узлов. */
    private val nodes = local.connections.toMutableList()

    /** Отображение идентификаторов компьютера в идентификаторы телефона. */
    val identifiers = mutableMapOf<String, String>()

    /** Сохранить название при отсутствии конфликта с учётом допустимой длины. */
    private fun unique(name: String, used: MutableSet<String>, max: Int): String {
        var label = name
        var number = 2
        while (!used.add(label.lowercase())) {
            val suffix = " (" + number++ + ")"
            label = name.take(max - suffix.length).trimEnd { it.isHighSurrogate() } + suffix
        }
        return label
    }

    /** Не заменять на телефоне URL, с которым пользователь работает независимо от компьютера. */
    private fun importSources(data: ClientSettings, access: Set<String>): Map<String, String> {
        val names = sources.mapTo(mutableSetOf()) { it.name.lowercase() }
        val mapping = mutableMapOf<String, String>()
        for (source in data.subscriptions) {
            val url = source.url?.takeIf { source.id in access }
            val existing =
                sources.find { url != null && it.url == url }
                    ?: sources.find { it.id == source.id && (url == null || it.url == null) }
            if (existing != null) {
                if (existing.url == null && url != null)
                    sources[sources.indexOf(existing)] = existing.copy(url = url)
                mapping[source.id] = existing.id
                continue
            }
            val id = if (sources.any { it.id == source.id }) newId() else source.id
            mapping[source.id] = id
            sources +=
                source.copy(
                    id = id,
                    name = unique(source.name, names, 80),
                    url = url,
                    auto = false,
                    result = null,
                )
        }
        return mapping
    }

    /** Зарезервировать свободную ячейку, сохраняя занятые ручными профилями номера. */
    private fun allocateSlot(used: MutableSet<Int>): Int =
        (1..BundleV1.PROFILE_LIMIT).firstOrNull { used.add(it) }
            ?: throw DisplayIssue(
                "Недостаточно места для ручных профилей. Выберите меньше записей на компьютере."
            )

    /** Повторный перенос известного сервера использует прежний счётчик расхода. */
    private fun importNodes(data: ClientSettings, sourceIds: Map<String, String>) {
        val names = local.manual.mapTo(mutableSetOf()) { it.name.lowercase() }
        val occupied = local.manual.mapTo(mutableSetOf()) { it.slot }
        val byId = nodes.associateBy { it.id }.toMutableMap()
        val byServer = nodes.associateBy { it.source to it.server }.toMutableMap()
        for (node in data.connections) {
            val source = node.source?.let { sourceIds.getValue(it) }
            val known =
                byId[node.id]?.takeIf { it.server == node.server && it.source == source }
                    ?: byServer[source to node.server]
            if (known != null) {
                identifiers[node.id] = known.id
                continue
            }

            val id = if (node.id in byId) newId() else node.id
            val slot = if (node.manual) allocateSlot(occupied) else 0
            val name = if (node.manual) unique(node.name, names, Profile.NAME_LIMIT) else node.name
            val added = node.copy(id = id, slot = slot, name = name, source = source)
            nodes += added
            byId[id] = added
            byServer[source to node.server] = added
            identifiers[node.id] = id
        }
    }

    /**
     * Добавить только новые лимиты. Действующие настройки, история и предупреждения остаются на
     * телефоне.
     */
    fun merge(data: ClientSettings, access: Set<String>, useLimits: Boolean): ClientSettings {
        val sourceIds = importSources(data, access)
        importNodes(data, sourceIds)
        val limits = local.limits.toMutableList()
        val limited = limits.mapTo(mutableSetOf()) { it.profile }
        if (useLimits)
            for (limit in data.limits) {
                val id = identifiers.getValue(limit.profile)
                if (limited.add(id)) limits += limit.copy(profile = id)
            }
        return local.copy(connections = nodes, subscriptions = sources, limits = limits)
    }
}
