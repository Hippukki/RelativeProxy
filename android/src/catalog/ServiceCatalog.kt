// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONObject

/**
 * Версия каталога, закреплённая пользователем.
 *
 * @property version Номер версии.
 * @property services Проверенные наборы сервисов.
 */
internal class ServiceCatalog
private constructor(val version: Int, val services: List<ServiceDefinition>) {
    /** Индекс уникальных идентификаторов. */
    private val byId = services.associateBy { it.id }

    init {
        require(
            version > 0 &&
                services.isNotEmpty() &&
                byId.size == services.size &&
                services.sumOf { it.members.size } <= ClientSettings.MAX_RULES
        )
    }

    /** Проверить наличие используемого сервиса, сохраняя правило при ошибке обновления. */
    fun get(id: String) =
        byId[id]
            ?: throw DisplayIssue(
                "В каталоге отсутствует сервис «$id». Сначала измените назначение."
            )

    /** Показать изменения для всех затронутых групп до сохранения. */
    fun describeUpdate(data: ClientSettings, newer: ServiceCatalog): String {
        if (newer.version <= version)
            throw DisplayIssue("Уже используется эта или более новая версия каталога.")
        val lines = mutableListOf<String>()
        for (group in data.groups) for (item in group.items.filter { it.kind == "service" }) {
            val before = get(item.name)
            val after = newer.get(item.name)
            val added = after.members - before.members.toSet()
            val removed = before.members - after.members.toSet()
            if (added.isEmpty() && removed.isEmpty() && before.coverage == after.coverage) continue
            lines += "«${group.name}» · ${after.name}"
            if (added.isNotEmpty()) lines += "Добавятся " + added.joinToString { it.name }
            if (removed.isNotEmpty()) lines += "Исключатся " + removed.joinToString { it.name }
            if (before.coverage != after.coverage) lines += after.coverage
        }
        return lines.joinToString("\n").ifBlank { "Для ваших назначений изменений нет." }
    }

    companion object {
        /** Максимум байтов в файле каталога. */
        const val MAX_BYTES = 1024 * 1024

        /** Ресурс текущей сборки, загружаемый при запуске процесса. */
        lateinit var builtIn: String

        /** Прочитать текущую или предложенную версию с ограничением глубины и размера. */
        fun read(json: String?): ServiceCatalog {
            try {
                val text = json ?: builtIn
                require(text.toByteArray().size <= MAX_BYTES)
                checkJsonDepth(text)
                val root = JSONObject(text)
                return ServiceCatalog(
                    root.get("version") as Int,
                    root.getJSONArray("services").readItems(256) { ServiceDefinition.read(this) },
                )
            } catch (_: Exception) {
                throw DisplayIssue("Каталог не распознан. Выберите проверенный файл services.json.")
            }
        }
    }
}
