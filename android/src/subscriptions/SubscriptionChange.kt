// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Предварительный результат замены списка одного поставщика.
 *
 * @property next Новый снимок для сохранения после подтверждения пользователем.
 * @property added Количество ранее неизвестных серверов.
 * @property removed Подтверждённые удаления без однозначной замены.
 * @property affected Имена затронутых маршрутов.
 * @property error Безопасное объяснение невозможности применить ответ.
 */
internal class SubscriptionChange
private constructor(
    val next: ClientSettings,
    val added: Int = 0,
    val removed: List<ConnectionRecord> = emptyList(),
    val affected: List<String> = emptyList(),
    val error: String? = null,
) {
    /** Только снятые с выбора узлы, от которых зависели активный выбор или правила. */
    val unresolved: List<ConnectionRecord> by lazy {
        val references = next.referenced()
        removed.filter { it.id == next.activeId || it.id in references }
    }

    /** Переназначить только явно выбранные пользователем записи до сохранения. */
    fun resolve(replacements: Map<String, String>): ClientSettings {
        val removedIds = unresolved.mapTo(mutableSetOf()) { it.id }
        require(replacements.keys.all { it in removedIds })
        return next.applyReplacements(replacements)
    }

    companion object {
        /** Найти повторный импорт в пределах устройства по URL без фрагмента. */
        fun find(data: ClientSettings, url: String): SubscriptionRecord? {
            val key = SubscriptionClient.address(url)
            return data.subscriptions.find {
                it.url != null && SubscriptionClient.address(it.url) == key
            }
        }

        /** При ошибке сохранить список и время последнего успешного обновления. */
        fun failure(
            data: ClientSettings,
            id: String,
            message: String,
            now: Long,
            expires: Long? = null,
        ) =
            data.copy(
                subscriptions =
                    data.subscriptions.map {
                        if (it.id == id)
                            it.copy(
                                lastAttempt = now,
                                result = message,
                                expires = expires ?: it.expires,
                            )
                        else it
                    }
            )

        /** Сопоставить только однозначные пары по поставщику, серверу и типу транспорта. */
        fun prepare(
            current: ClientSettings,
            selected: SubscriptionRecord,
            preview: SubscriptionPreview,
            now: Long,
        ): SubscriptionChange {
            val error = preview.error(now)
            if (error != null) return rejected(current, selected, preview, error, now)

            val old = current.connections.filter { it.source == selected.id }
            val incoming = readIncoming(preview, selected.id)
            val linked = matchServers(old, incoming)
            val fresh =
                incoming.map { server ->
                    val prior = linked[server.id] ?: return@map server
                    server.copy(id = prior.id, favorite = prior.favorite)
                }
            val retained = linked.values.mapTo(mutableSetOf()) { it.id }
            val missing = old.filterNot { it.id in retained }
            val partial = preview.items.any { it.damaged }
            val removed = if (partial) emptyList() else missing
            val affected = current.affected(removed.map { it.id }.toSet()).map { it.name }
            val result =
                describeUpdate(
                    fresh.size,
                    preview.items.size,
                    partial,
                    removed.size,
                    affected.isNotEmpty(),
                )
            val updated =
                selected.copy(
                    lastAttempt = now,
                    lastSuccess = now,
                    result = result,
                    upload = preview.upload,
                    download = preview.download,
                    total = preview.total,
                    expires = preview.expires,
                )
            val next =
                current.copy(
                    subscriptions =
                        current.subscriptions.filterNot { it.id == updated.id } + updated,
                    connections =
                        current.connections.filterNot { it.source == updated.id } +
                            fresh +
                            (if (partial) missing else emptyList()),
                )
            return SubscriptionChange(next, incoming.size - linked.size, removed, affected)
        }

        /** При неудачной замене ссылки не изменять состояние действующей подписки. */
        private fun rejected(
            current: ClientSettings,
            selected: SubscriptionRecord,
            preview: SubscriptionPreview,
            error: String,
            now: Long,
        ): SubscriptionChange {
            val sameSource =
                current.subscriptions.any { it.id == selected.id && it.url == selected.url }
            if (!sameSource) return SubscriptionChange(current, error = error)
            val expired = preview.expires?.takeIf { it <= now }
            val next = failure(current, selected.id, error, now, expired)
            return SubscriptionChange(next, error = error)
        }

        /** Получить совместимые уникальные подключения в порядке ответа поставщика. */
        private fun readIncoming(preview: SubscriptionPreview, sourceId: String) =
            preview.items
                .mapNotNull { item ->
                    val server = item.server ?: return@mapNotNull null
                    ConnectionRecord(
                        item.name,
                        server,
                        source = sourceId,
                        country = item.country,
                        externalId = item.externalId,
                    )
                }
                .distinctBy(::exact)

        /** Переносить выбор только при однозначном соответствии с обеих сторон. */
        private fun matchServers(
            old: List<ConnectionRecord>,
            incoming: List<ConnectionRecord>,
        ): Map<String, ConnectionRecord> {
            val linked = mutableMapOf<String, ConnectionRecord>()
            val used = mutableSetOf<String>()
            /** Сопоставить ещё не занятые узлы только при единственной паре для текущего ключа. */
            fun match(key: (ConnectionRecord) -> String?) {
                val before = old.filterNot { it.id in used }.groupBy(key)
                val after = incoming.filterNot { it.id in linked }.groupBy(key)
                for ((id, entries) in after) {
                    if (id == null) continue
                    val entry = entries.singleOrNull() ?: continue
                    val previous = before[id]?.singleOrNull() ?: continue
                    if (
                        previous.externalId != null &&
                            entry.externalId != null &&
                            previous.externalId != entry.externalId
                    )
                        continue
                    linked[entry.id] = previous
                    used.add(previous.id)
                }
            }
            match { entry -> entry.externalId?.let { entry.server.scheme + "/" + it } }
            match(::exact)
            match(::endpoint)
            return linked
        }

        /** Объяснить пропуски и последствия отзыва серверов без данных доступа. */
        private fun describeUpdate(
            received: Int,
            total: Int,
            partial: Boolean,
            removed: Int,
            affected: Boolean,
        ) = buildString {
            append("Получено $received из $total")
            if (partial) append(". Ответ неполный, прежние серверы сохранены.")
            if (removed > 0) append(". Выведено из выбора $removed.")
            if (affected) append(" Проверьте назначения в «Маршрутах».")
        }

        /** Ключ узла без отображаемого имени и положения в списке. */
        private fun endpoint(server: ConnectionRecord) =
            with(server.server) {
                listOf(scheme, host, port.toString(), sni, publicKey, serviceName).joinToString(
                    "\u0000"
                ) {
                    it.orEmpty()
                }
            }

        /** Различить записи одного узла в оперативной памяти без вывода реквизитов. */
        private fun exact(server: ConnectionRecord) =
            with(server.server) {
                listOf(
                        endpoint(server),
                        username,
                        password,
                        shortId,
                        obfsPassword,
                        server.externalId,
                    )
                    .joinToString("\u0000") { it.orEmpty() }
            }
    }
}
