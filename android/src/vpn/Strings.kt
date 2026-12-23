// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import io.nekohasekai.libbox.StringIterator

/**
 * Адаптер списка строк для итератора libbox.
 *
 * @property items Исходные элементы в порядке передачи.
 */
internal class Strings(private val items: List<String>) : StringIterator {
    /** Итератор текущего обхода. */
    private val values = items.iterator()

    /**
     * Получить следующую строку.
     *
     * @return Очередной элемент списка.
     */
    override fun next() = values.next()

    /**
     * Проверить наличие следующей строки.
     *
     * @return Истина до конца списка.
     */
    override fun hasNext() = values.hasNext()

    /**
     * Получить исходный размер списка.
     *
     * @return Общее количество строк.
     */
    override fun len() = items.size
}
