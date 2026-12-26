// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONArray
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
            version >= 0 &&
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

    /** Локальный импорт не сбрасывает пользовательские наборы, отсутствующие в новом файле. */
    fun importLocal(incoming: ServiceCatalog): String? {
        if (incoming.version <= version || incoming.services.any { it.source != null })
            throw DisplayIssue("Выберите локальный каталог с более высокой версией.")
        return merge(incoming)
    }

    /**
     * В RP2 номер локального файла относится только к наборам его владельца. Пока на телефоне
     * остаются свои наборы, порог следующего импорта задаёт телефон.
     */
    fun receive(desktop: ServiceCatalog): String? {
        val retained = services.filter { it.source == null && it.id !in desktop.byId }
        val origin =
            when {
                retained.isNotEmpty() -> this
                desktop.services.any { it.source == null } -> desktop
                else -> ServiceCatalog(0, emptyList())
            }
        return origin.pack(desktop.services + retained)
    }

    /** Возвращает старые условия без потери наборов, добавленных после обновления. */
    fun merge(previous: ServiceCatalog) =
        previous.pack(previous.services + services.filter { it.id !in previous.byId })

    /**
     * Записываем только выбранные правила V2Fly. Нулевая версия защищает от потери full на старом
     * клиенте.
     */
    fun pack(entries: Collection<ServiceDefinition>): String? {
        if (entries.isEmpty()) return null
        checkSize(entries.size, entries.sumOf { it.members.size })
        val format = if (entries.all { it.source == null }) version else 0
        val text =
            obj(
                    "version" to format,
                    "localVersion" to version,
                    "services" to JSONArray(entries.map { it.json() }),
                )
                .toString()
        if (text.toByteArray().size > MAX_BYTES)
            throw DisplayIssue("Размер назначений превышает 1 МиБ.")
        return text
    }

    companion object {
        /** Размер импортируемого или закреплённого JSON. */
        const val MAX_BYTES = 1024 * 1024

        /** Ограничиваем число раскрытых условий до чтения следующего набора. */
        fun checkSize(count: Int, rules: Int) {
            if (count > 256 || rules > ClientSettings.MAX_RULES)
                throw DisplayIssue("Выберите меньше наборов. Доступно 4096 условий и 256 сервисов.")
        }

        /** Только выбранные сервисы должны попадать в план сеанса и обмен. */
        fun used(data: ClientSettings) =
            data.groups.flatMap { it.items }.filter { it.kind == "service" }.map { it.name }.toSet()

        /** Версии только назначенных наборов. */
        fun versions(data: ClientSettings): String {
            val catalog = read(data.catalog)
            return used(data)
                .map { catalog.get(it).release ?: "локальная " + catalog.version }
                .distinct()
                .joinToString()
                .ifEmpty { "нет назначений" }
        }

        /** Читает существующие настройки без замены составов данными из сети. */
        fun read(json: String?): ServiceCatalog {
            try {
                val text = json ?: return ServiceCatalog(0, emptyList())
                require(text.toByteArray().size <= MAX_BYTES)
                checkJsonDepth(text)
                val root = JSONObject(text)
                val version = root.get("version") as Int
                val services =
                    root.getJSONArray("services").readItems(256) { ServiceDefinition.read(this) }
                require(
                    services.isNotEmpty() && (version == 0 || services.all { it.source == null })
                )
                return ServiceCatalog(
                    if (version == 0) root.get("localVersion") as Int else version,
                    services,
                )
            } catch (_: Exception) {
                throw DisplayIssue("Каталог не распознан. Выберите проверенный файл services.json.")
            }
        }
    }
}
