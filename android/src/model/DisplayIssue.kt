// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Ошибка с безопасным пояснением для формы или уведомления.
 *
 * @param message Текст ошибки.
 */
internal class DisplayIssue(message: String) : Exception(message)
