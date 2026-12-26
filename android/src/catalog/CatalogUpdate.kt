// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Изменения поддерживаемых адресов отдельно от выбора пользователя.
 *
 * @property original JSON до обновления для сохранения без повторной сериализации.
 * @property saved Проверенный состав исходного снимка.
 */
internal class CatalogUpdate(private val original: String?, private val saved: ServiceCatalog) {
    /** Замены без пропущенных условий. */
    private val complete = mutableMapOf<String, ServiceDefinition>()

    /** Для этих наборов требуется отдельный выбор перед просмотром последствий. */
    private val partial = mutableMapOf<String, ServiceDefinition>()

    /** Причины сохранения набора или ограничения предлагаемой версии. */
    val notes = mutableListOf<String>()

    /** Есть изменения в полностью поддерживаемых наборах. */
    val hasComplete
        get() = complete.isNotEmpty()

    /** В частичных наборах изменились поддерживаемые адреса. */
    val hasPartial
        get() = partial.isNotEmpty()

    /** При повторной проверке без разницы уведомление не нужно. */
    val notice
        get() =
            when {
                hasPartial -> "Изменились адреса наборов с частичным покрытием."
                hasComplete -> "Доступны изменения наборов."
                else -> null
            }

    /** Новые условия ещё не записываются и не меняют запущенный VPN. */
    fun add(service: ServiceDefinition, skipped: Int) {
        if (skipped == 0) complete[service.id] = service
        else {
            partial[service.id] = service
            notes +=
                "${service.name} · частичное покрытие. Условий вне правил — $skipped. Можно сравнить доступные адреса или сохранить прежний набор."
        }
    }

    /** Собираем черновик для проверки конфликтов и подтверждения. */
    fun build(includePartial: Boolean = false): String? {
        if (!hasComplete && !(includePartial && hasPartial)) return original
        return saved.pack(
            saved.services.map { old ->
                complete[old.id] ?: (if (includePartial) partial[old.id] else null) ?: old
            }
        )
    }
}
