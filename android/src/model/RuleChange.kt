// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Результат редактирования правила до сохранения.
 *
 * @property rules Предлагаемый набор правил.
 * @property changesRoute Признак переноса существующего правила в другой список.
 */
internal data class RuleChange(val rules: Rules, val changesRoute: Boolean)
