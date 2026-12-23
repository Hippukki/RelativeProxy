// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.view.View
import android.view.ViewGroup
import android.widget.BaseAdapter

/** Адаптер отфильтрованных строк журнала. */
internal class EventsAdapter : BaseAdapter() {
    /** События от новых к старым. */
    var rows: List<LogRow> = emptyList()

    /**
     * Получить размер текущей выборки.
     *
     * @return Количество видимых событий в списке.
     */
    override fun getCount() = rows.size

    /**
     * Получить запись для строки.
     *
     * @param position Индекс в текущей выборке.
     * @return Запись журнала.
     */
    override fun getItem(position: Int) = rows[position]

    /**
     * Получить идентификатор строки.
     *
     * @param position Индекс в выборке.
     * @return Индекс строки в формате Long.
     */
    override fun getItemId(position: Int) = position.toLong()

    /**
     * Подготовить или переиспользовать строку списка.
     *
     * @param index Индекс записи.
     * @param view Ранее созданное представление.
     * @param parent Контейнер списка.
     * @return Строка для отображения.
     */
    override fun getView(index: Int, view: View?, parent: ViewGroup): View {
        val holder = view?.tag as? EventView ?: EventView(parent.context)
        holder.bind(rows[index])
        return holder.root
    }
}
