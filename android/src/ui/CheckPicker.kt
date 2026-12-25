// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.widget.ArrayAdapter
import android.widget.ListView

/**
 * Показать список с поиском и запомнить отметки, скрытые фильтром.
 *
 * @param title Подпись выбора.
 * @param items Ключи и полные подписи вариантов.
 * @param selected Начальный список ключей.
 * @param single Режим выбора одного значения в списке.
 * @param submit Действие только при подтверждении.
 */
internal fun Main.pick(
    title: String,
    items: List<Pair<String, String>>,
    selected: Collection<String>,
    single: Boolean = false,
    submit: (List<String>) -> Unit,
) {
    val column = column()
    column.setPadding(dp(18), 0, dp(18), 0)
    val search = column.field("", "Поиск по названию", "", 128)
    search.contentDescription = "Поиск"
    search.icon(R.drawable.ic_search, Hint)
    val status = column.add(label("", 13, Soft), top = 10)
    val list =
        column.add(
            choiceList(single),
            height = minOf(dp(360), resources.displayMetrics.heightPixels / 3),
            top = 8,
        )
    val chosen = selected.toMutableSet()
    /** Обновить число отмеченных записей с учётом скрытых поиском. */
    fun count() {
        status.text =
            if (list.count == 0) "Совпадений нет" else "Выбрано ${chosen.size} из ${items.size}"
    }
    /** Показать подходящие элементы, сохраняя отметки полного списка. */
    fun filter(query: String) {
        val term = query.trim()
        val shown = items.filter { it.second.contains(term, ignoreCase = true) }
        list.showOptions(shown, chosen, ::count)
        count()
    }
    search.watchText(::filter)
    filter("")
    val dialog =
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle(title)
                .setView(column)
                .setNegativeButton("Отмена", null)
                .setPositiveButton("Выбрать", null)
        )
    dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
        val answer = items.map { it.first }.filter { it in chosen }
        if (single && answer.size != 1) {
            say("Выберите вариант.")
            return@setOnClickListener
        }
        submit(answer)
        dialog.dismiss()
    }
}

/** Создать список с одним или несколькими независимыми флажками. */
private fun Main.choiceList(single: Boolean): ListView =
    ListView(this).apply {
        choiceMode = if (single) ListView.CHOICE_MODE_SINGLE else ListView.CHOICE_MODE_MULTIPLE
        isSaveEnabled = false
        divider = android.graphics.drawable.ColorDrawable(Border)
        dividerHeight = dp(1)
        selector = android.graphics.drawable.ColorDrawable(Raised)
    }

/** Восстановить отметки видимых вариантов после поиска и сохранить остальные в общем наборе. */
private fun ListView.showOptions(
    shown: List<Pair<String, String>>,
    chosen: MutableSet<String>,
    updateCount: () -> Unit,
) {
    val single = choiceMode == ListView.CHOICE_MODE_SINGLE
    clearChoices()
    adapter =
        ArrayAdapter(
            context,
            if (single) android.R.layout.simple_list_item_single_choice
            else android.R.layout.simple_list_item_multiple_choice,
            shown.map { it.second },
        )
    shown.forEachIndexed { index, option ->
        if (option.first in chosen) setItemChecked(index, true)
    }
    setOnItemClickListener { _, _, index, _ ->
        if (single) chosen.clear()
        val id = shown[index].first
        if (isItemChecked(index)) chosen += id else chosen -= id
        updateCount()
    }
}
