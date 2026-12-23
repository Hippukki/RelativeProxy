package app.relativeproxy

/** Уровень события журнала. */
internal enum class Severity {
    /** Штатное действие клиента. */
    INFO,

    /** Предупреждение или частичный сбой. */
    WARNING,

    /** Неудачное выполнение операции. */
    ERROR,
}
