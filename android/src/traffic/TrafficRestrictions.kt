// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Состояние ограничений по одному снимку расхода для VPN и прогноза.
 *
 * @property closed Все профили с обязательной остановкой.
 * @property unavailable Подмножество закрытых профилей, для которых нельзя подтвердить расход.
 */
internal data class TrafficRestrictions(val closed: Set<String>, val unavailable: Set<String>) {
    companion object {
        /** Отказ учёта важнее суммы, которая может быть неполной. */
        fun calculate(
            seeds: Collection<TrafficSeed>,
            limits: Map<String, TrafficLimit>,
            storageFailed: Boolean,
        ): TrafficRestrictions {
            val closed = mutableSetOf<String>()
            val unavailable = mutableSetOf<String>()
            for (seed in seeds) {
                val limit = limits.getValue(seed.profile)
                if (!limit.stop) continue
                val failed = storageFailed || seed.unavailable
                if (failed) unavailable += seed.profile
                if (failed || seed.used >= limit.bytes) closed += seed.profile
            }
            return TrafficRestrictions(closed, unavailable)
        }
    }
}
