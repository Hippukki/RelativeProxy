package app.relativeproxy

/**
 * Результат редактирования правила до сохранения.
 *
 * @property rules Предлагаемый набор правил.
 * @property changesRoute Признак переноса существующего правила в другой список.
 */
internal data class RuleChange(val rules: Rules, val changesRoute: Boolean)
