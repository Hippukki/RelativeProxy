// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONObject

/** Связывает диапазоны выпуска с метаданными Relative Proxy только при выборе сервиса. */
internal class CatalogDirectory(val release: V2FlyRelease, metadata: JSONObject) {
    /** Названия и программы не поступают из сетевого выпуска. */
    private val labels =
        metadata.getJSONArray("services").readItems(256) { this }.associateBy { it.str("id") }

    /** Идентификаторы совместимы с существующими группами. В исходных именах нет подчёркиваний. */
    private val entries = buildMap {
        for ((id, label) in labels) (release.sets[id] ?: release.sets[label.str("source")])?.let {
            put(id, it)
        }
        for (item in release.sets.values) {
            val id = item.name.replace('!', '_')
            if (id !in this) put(id, item)
        }
    }

    /** Предупреждение отображается уже в списке поиска. */
    private fun V2FlySet.warning() =
        when {
            count == unsupported -> " · только просмотр, нет совместимых условий"
            count > ClientSettings.MAX_RULES -> " · только просмотр, более 4096 условий"
            unsupported > 0 -> " · без regexp, keyword и localhost ($unsupported)"
            else -> ""
        }

    /** Поиск охватывает сохранённые локальные назначения и весь выпуск. */
    fun choices(saved: ServiceCatalog): List<Pair<String, String>> {
        val pinned = saved.services.associateBy { it.id }
        return (entries.keys + pinned.keys).map { id ->
            val selected = pinned[id]
            val label = labels[id]
            val icon = label?.str("icon") ?: "◇"
            val title =
                if (selected != null)
                    buildString {
                        append(selected.name)
                        if (selected.source == null) append(" · локальный")
                        else if (selected.release != release.tag) append(" · закреплён")
                        if (selected.source == "openai") append(" · общий OpenAI")
                        if (selected.source == "github") append(" · включает npm")
                    }
                else {
                    val item = entries.getValue(id)
                    buildString {
                        append(label?.str("name") ?: item.name)
                        if (item.broad) append(" · категория")
                        if (item.name == "openai") append(" · общий OpenAI")
                        if (item.name == "github") append(" · включает npm")
                        append(item.warning())
                    }
                }
            id to "$icon  $title"
        }
    }

    /**
     * В компактной сетке нет частичных наборов. Для них требуется поиск с полным предупреждением.
     */
    fun shortcuts(saved: ServiceCatalog): List<Pair<String, String>> {
        val pinned = saved.services.associateBy { it.id }
        return labels.mapNotNull { (id, label) ->
            val selected = pinned[id]
            val entry = entries[id]
            if (
                selected == null &&
                    (entry == null ||
                        entry.unsupported > 0 ||
                        entry.count > ClientSettings.MAX_RULES)
            )
                return@mapNotNull null
            val name = selected?.name ?: label.str("name")
            val source = if (selected != null) selected.source else entry?.name
            val warning =
                when (source) {
                    "openai" -> " · OpenAI"
                    "github" -> " · включает npm"
                    else -> ""
                }
            id to (label.str("icon") + "  " + name + warning)
        }
    }

    /** Для больших наборов показываем все адреса без передачи их ядру. */
    fun describe(id: String, saved: ServiceCatalog): String {
        saved.services
            .find { it.id == id }
            ?.let {
                return it.description()
            }
        val entry = entries.getValue(id)
        if (entry.count <= ClientSettings.MAX_RULES && entry.count > entry.unsupported)
            return expand(id, entry).description()
        return entry.name + entry.warning() + "\n" + release.rules(entry).joinToString("\n")
    }

    /** Приложения добавляются только из проверенных локальных метаданных. */
    private fun expand(id: String, entry: V2FlySet): ServiceDefinition {
        val label = labels[id]
        if (entry.count > ClientSettings.MAX_RULES || entry.count == entry.unsupported)
            throw DisplayIssue(
                "Набор «${entry.name}» доступен только для просмотра." + entry.warning()
            )
        val domains = mutableListOf<String>()
        val full = mutableListOf<String>()
        for (rule in release.rules(entry)) {
            if (rule.startsWith("full:")) full += rule.substring(5)
            else domains += rule.substring(7)
        }
        val fallback = if (entry.broad) "широкая категория" else "сервис"
        return ServiceDefinition(
            id,
            label?.str("name") ?: entry.name,
            domains,
            label?.getJSONArray("windows")?.strings(512).orEmpty(),
            label?.getJSONArray("android")?.strings(512).orEmpty(),
            (label?.str("coverage") ?: "V2Fly · $fallback") + entry.warning(),
            full,
            release.tag,
            entry.name,
        )
    }

    /**
     * Раскрываем только новые назначения. Остальные получают прежние условия даже после фоновой
     * проверки.
     */
    fun pin(draft: ClientSettings): String? {
        val saved = ServiceCatalog.read(draft.catalog)
        val ids = ServiceCatalog.used(draft)
        val keep = saved.services.filter { it.source == null || it.id in ids }.toMutableList()
        val missing = ids - keep.map { it.id }.toSet()
        if (missing.isEmpty() && keep.size == saved.services.size) return draft.catalog
        var count = keep.sumOf { it.members.size }
        ServiceCatalog.checkSize(keep.size + missing.size, count)
        for (id in missing) {
            val entry =
                entries[id] ?: throw DisplayIssue("Откройте каталог заново. Набор недоступен.")
            val expanded = expand(id, entry)
            count += expanded.members.size
            ServiceCatalog.checkSize(keep.size + 1, count)
            keep += expanded
        }
        return saved.pack(keep)
    }

    /** Удалённые сервисы и несовместимые обновления не заменяют работающие назначения. */
    fun propose(data: ClientSettings): CatalogUpdate {
        val saved = ServiceCatalog.read(data.catalog)
        val ids = ServiceCatalog.used(data)
        val update = CatalogUpdate(data.catalog, saved)
        var expandedCount = 0
        for (old in saved.services.filter { it.id in ids }) {
            if (old.release == release.tag) continue
            val entry = entries[old.id]
            if (
                entry == null ||
                    entry.name != (old.source ?: old.id) ||
                    entry.unsupported == entry.count ||
                    entry.count > ClientSettings.MAX_RULES ||
                    old.source == null && entry.unsupported != 0
            ) {
                val reason =
                    if (entry?.name == "openai") "Общий OpenAI можно выбрать отдельно в редакторе."
                    else
                        "Нет совместимой замены. Проверьте набор или добавьте свои адреса в группе."
                update.notes += "${old.name} · оставлен прежний состав. $reason"
                continue
            }
            val proposed = expand(old.id, entry)
            if (old.source != null && old.members.toSet() == proposed.members.toSet()) {
                if (entry.unsupported != 0)
                    update.notes +=
                        "${old.name} · доступные адреса не изменились${entry.warning()}."
                continue
            }
            expandedCount += proposed.members.size
            ServiceCatalog.checkSize(ids.size, expandedCount)
            update.add(proposed, entry.unsupported)
        }
        return update
    }
}
