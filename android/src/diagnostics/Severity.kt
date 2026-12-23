// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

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
