// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Изменения поддерживаемых адресов отдельно от выбора пользователя.
 *
 * @property original JSON до обновления для сохранения без повторной сериализации.
 * @property saved Проверенный состав исходного снимка.
 * @property directory Выпуск, по которому пользователь открыл сравнение.
 */
internal class CatalogUpdate(
    private val original: String?,
    private val saved: ServiceCatalog,
    private val directory: CatalogDirectory,
) {
    /** До выбора храним смещения без копий адресов всех возможных замен. */
    private val changes = mutableMapOf<String, V2FlySet>()

    /** Причины сохранения набора или ограничения предлагаемой версии. */
    val notes = mutableListOf<String>()

    /** Есть изменения в полностью поддерживаемых наборах. */
    val hasComplete
        get() = changes.values.any { it.unsupported == 0 }

    /** В частичных наборах изменились поддерживаемые адреса. */
    val hasPartial
        get() = changes.values.any { it.unsupported != 0 }

    /** При повторной проверке без разницы уведомление не нужно. */
    val notice
        get() =
            when {
                hasPartial -> "Изменились адреса наборов с частичным покрытием."
                hasComplete -> "Доступны изменения наборов."
                else -> null
            }

    /** Новые условия ещё не записываются и не меняют запущенный VPN. */
    fun add(service: ServiceDefinition, entry: V2FlySet) {
        changes[service.id] = entry
        if (entry.unsupported != 0)
            notes +=
                "${service.name} · частичное покрытие. Условий вне правил — ${entry.unsupported}. Можно сравнить доступные адреса или сохранить прежний набор."
    }

    /** Собираем черновик для проверки конфликтов и подтверждения. */
    fun build(includePartial: Boolean = false): String? {
        if (!hasComplete && !(includePartial && hasPartial)) return original
        // В лимит входят и прежние условия наборов, которые решили не обновлять.
        var count = 0
        val selected =
            saved.services.map { old ->
                val entry = changes[old.id]
                val service =
                    if (entry != null && (includePartial || entry.unsupported == 0))
                        directory.expand(old.id, entry)
                    else old

                count += service.members.size
                ServiceCatalog.checkSize(saved.services.size, count)
                service
            }
        return saved.pack(selected)
    }
}
