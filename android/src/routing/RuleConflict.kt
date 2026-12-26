// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Два равноценных назначения. Обрабатывается редактором до применения.
 *
 * @property first Первая группа с совпавшим условием.
 * @property second Вторая группа с совпавшим условием.
 */
internal class RuleConflict(val first: RuleMatch, val second: RuleMatch) :
    Exception(
        "«${first.member?.name}» есть в группах «${first.group.name}» и «${second.group.name}»."
    ) {
    /** Перенести явную запись или добавить узкое исключение к выбранному набору. */
    fun resolve(draft: ClientSettings, chosen: String): ClientSettings {
        val winner = if (chosen == first.group.id) first else second
        require(winner.group.id == chosen)
        val other = if (winner === first) second else first
        val member = requireNotNull(winner.member)
        return draft.copy(
            groups =
                draft.groups.mapNotNull { group ->
                    when {
                        winner.services.isNotEmpty() && group.id == chosen ->
                            group.copy(items = group.items + member)
                        winner.services.isEmpty() && group.id == other.group.id -> {
                            val left = group.items.filterNot { it.key == member.key }
                            if (left.isEmpty()) null else group.copy(items = left)
                        }
                        else -> group
                    }
                }
        )
    }
}
