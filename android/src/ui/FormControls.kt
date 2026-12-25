// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.text.Editable
import android.text.InputFilter
import android.text.InputType
import android.text.TextWatcher
import android.view.View
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView

/** Наблюдать за поиском без пересоздания экрана и потери фокуса клавиатуры. */
internal fun EditText.watchText(changed: (String) -> Unit) {
    addTextChangedListener(
        object : TextWatcher {
            /** Обновить результаты по окончательному содержимому поля. */
            override fun afterTextChanged(value: Editable?) = changed(value?.toString().orEmpty())

            /** Оставить прежнюю выборку до завершения редактирования. */
            override fun beforeTextChanged(
                text: CharSequence?,
                start: Int,
                count: Int,
                after: Int,
            ) = Unit

            /** Пропустить промежуточный текст до завершения правок. */
            override fun onTextChanged(text: CharSequence?, start: Int, before: Int, count: Int) =
                Unit
        }
    )
}

/** Открыть список команд с заранее заданными действиями. */
internal fun Main.menu(
    title: String,
    items: List<Pair<String, () -> Unit>>,
    details: String? = null,
    icons: List<Int> = emptyList(),
) {
    if (items.size > 12 && details == null) {
        secureDialog(
            AlertDialog.Builder(this).setTitle(title).setItems(
                items.map { it.first }.toTypedArray()
            ) { _, index ->
                items[index].second()
            }
        )
        return
    }
    val content = column()
    content.setPadding(dp(18), 0, dp(18), dp(12))
    if (details != null) content.notice(details)
    val rows = content.card()
    lateinit var dialog: AlertDialog
    items.forEachIndexed { index, (caption, command) ->
        val item =
            rows.listRow {
                dialog.dismiss()
                command()
            }
        val accent = if (caption.startsWith("Удалить")) Rose else Text
        icons.getOrNull(index)?.let { item.tile(it, if (index % 2 == 0) Mint else Sky) }
        val left = if (index < icons.size) 10 else 1
        item.add(label(caption, 14, accent, true), 0, left = left, weight = 1f)
        item.add(symbol(R.drawable.ic_chev, Hint), dp(15), dp(15), left = 5)
    }
    dialog =
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle(title)
                .setView(ScrollView(this).apply { addView(content) })
                .setNegativeButton("Закрыть", null)
        )
}

/**
 * Добавить строку с заголовком и действием.
 *
 * @param title Основная подпись.
 * @param subtitle Пояснение.
 * @param accent Признак выделения.
 * @param click Действие при нажатии.
 */
internal fun LinearLayout.item(
    title: String,
    subtitle: String,
    accent: Boolean = false,
    click: () -> Unit,
) =
    with(context) {
        val container = add(row(), top = 10)
        container.setPadding(dp(14), dp(12), dp(12), dp(12))
        container.minimumHeight = dp(56)
        pressable(
            container,
            if (accent) Selected else Panel,
            if (accent) 0xff28685f.toInt() else Border,
            click,
        )
        val labels = container.add(column(), 0, weight = 1f)
        labels.add(label(title, 15, if (accent) Mint else Text, true))
        if (subtitle.isNotEmpty()) labels.add(label(subtitle, 13, Soft), top = 3)
        container.add(
            symbol(R.drawable.ic_chev, if (accent) Mint else Hint),
            dp(15),
            dp(15),
            left = 9,
        )
    }

/**
 * Добавить заголовок раздела.
 *
 * @param text Название раздела.
 * @return Элемент заголовка.
 */
internal fun LinearLayout.section(text: String) =
    with(context) { add(label(text, 16, Text, true), top = 17) }

/**
 * Добавить пояснение к настройкам.
 *
 * @param text Текст пояснения.
 * @return Текстовый элемент.
 */
internal fun LinearLayout.note(text: String) =
    with(context) { add(label(text, 13, Hint), top = 10) }

/**
 * Создать поле с ограничением длины.
 *
 * @param title Название поля.
 * @param hint Подсказка.
 * @param value Начальное значение.
 * @param max Предельная длина.
 * @param mode Тип ввода Android.
 * @return Поле редактирования.
 */
internal fun LinearLayout.field(
    title: String,
    hint: String,
    value: String,
    max: Int,
    mode: Int = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS,
): EditText =
    with(context) {
        if (title.isNotEmpty()) add(label(title, 13, Soft, true), top = 12)
        add(
            EditText(context).apply {
                setSingleLine(true)
                inputType = mode
                setText(value)
                setTextColor(Text)
                setHintTextColor(Hint)
                this.hint = hint
                textSize = 16f
                minHeight = dp(48)
                background =
                    android.graphics.drawable.StateListDrawable().apply {
                        addState(intArrayOf(android.R.attr.state_focused), shape(Panel, 10, Mint))
                        addState(intArrayOf(), shape(Panel, 10, Outline))
                    }
                isSaveEnabled = false
                importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
                filters = arrayOf(InputFilter.LengthFilter(max))
                setPadding(dp(13), dp(12), dp(13), dp(12))
            },
            top = 5,
        )
    }

/**
 * Показать форму с проверкой ввода и выводом ошибки.
 *
 * @param title Заголовок.
 * @param body Поля формы.
 * @param saveText Подпись подтверждения.
 * @param submit Обработчик сохранения.
 */
internal fun Main.form(
    title: String,
    body: LinearLayout,
    saveText: String = "Сохранить",
    submit: () -> Unit,
) {
    body.setPadding(dp(20), dp(6), dp(20), dp(8))
    val errorLabel = body.add(label("", 14, Rose), top = 6)
    errorLabel.visibility = View.GONE
    val dialog =
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle(title)
                .setView(ScrollView(this).apply { addView(body) })
                .setNegativeButton("Отмена", null)
                .setPositiveButton(saveText, null)
        )
    dialog.getButton(-1).setOnClickListener {
        try {
            submit()
            dialog.dismiss()
        } catch (error: Exception) {
            errorLabel.visibility = View.VISIBLE
            errorLabel.text =
                if (error is DisplayIssue) error.message else "Проверьте значения и длину полей."
            errorLabel.post {
                errorLabel.requestRectangleOnScreen(
                    android.graphics.Rect(0, 0, errorLabel.width, errorLabel.height)
                )
            }
        }
    }
}
