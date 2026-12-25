// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.animation.ValueAnimator
import android.app.AlertDialog
import android.content.Context
import android.content.res.ColorStateList
import android.graphics.Color
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.RippleDrawable
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView

/** Снизить контраст отключённых команд, не теряя исходный цвет активных. */
internal fun enabledColors(color: Int) =
    ColorStateList(
        arrayOf(intArrayOf(-android.R.attr.state_enabled), intArrayOf()),
        intArrayOf(Hint, color),
    )

/** Перейти к одноколоночной компоновке при нехватке места для двух подписей. */
internal val Context.largeText: Boolean
    get() = resources.configuration.fontScale > 1.2f || resources.configuration.screenWidthDp < 342

/** Сохранить полное название в дереве доступности и ограничить его в компактном списке. */
internal fun TextView.limitLines(count: Int = 1): TextView = apply {
    maxLines = count
    ellipsize = TextUtils.TruncateAt.END
}

/** Создать векторный значок без повторения подписи для средств доступности. */
internal fun Context.symbol(resource: Int, tint: Int) =
    ImageView(this).apply {
        setImageResource(resource)
        setColorFilter(tint)
        scaleType = ImageView.ScaleType.FIT_CENTER
        importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
    }

/** Добавить небольшой значок к тексту команды с учётом направления письма. */
internal fun TextView.icon(resource: Int, color: Int, size: Int = 17): TextView = apply {
    val drawable = context.getDrawable(resource)?.mutate() ?: return@apply
    drawable.setTint(color)
    drawable.setBounds(0, 0, context.dp(size), context.dp(size))
    compoundDrawablePadding = context.dp(6)
    setCompoundDrawablesRelative(drawable, null, null, null)
}

/** Обеспечить область касания 48 dp для одиночной кнопки с пиктограммой. */
internal fun Context.iconAction(resource: Int, name: String, tint: Int = Soft, click: () -> Unit) =
    symbol(resource, tint).apply {
        contentDescription = name
        importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_YES
        minimumHeight = dp(48)
        minimumWidth = dp(48)
        setPadding(dp(13), dp(13), dp(13), dp(13))
        pressable(this, Color.TRANSPARENT, 0, click)
    }

/** Показать компактную текстовую команду с доступной областью касания. */
internal fun Context.link(title: String, icon: Int? = null, click: () -> Unit): TextView =
    button(title, color = Mint, click = click).apply {
        textSize = 13f
        setPadding(dp(5), dp(5), dp(5), dp(5))
        if (icon != null) this.icon(icon, Mint)
        pressable(this, Color.TRANSPARENT, 0, click)
    }

/** Подложка с контуром и обрезкой содержимого по скруглённым углам. */
internal fun LinearLayout.card(
    top: Int = 10,
    fill: Int = Panel,
    border: Int = Border,
): LinearLayout =
    add(
        context.column().apply {
            background = context.shape(fill, 15, border)
            clipToOutline = true
            setPadding(1, 1, 1, 1)
        },
        top = top,
    )

/** Разделить только соседние строки внутри общей карточки. */
internal fun LinearLayout.divider() {
    if (childCount > 0)
        add(View(context).apply { setBackgroundColor(Border) }, height = context.dp(1))
}

/** Оформить строку внутри общего контура с реакцией на нажатие по всей ширине. */
internal fun LinearLayout.listRow(fill: Int = Panel, click: (() -> Unit)? = null): LinearLayout {
    divider()
    val line = add(context.row())
    line.minimumHeight = context.dp(56)
    line.setPadding(context.dp(12), context.dp(10), context.dp(9), context.dp(10))
    if (click == null) line.setBackgroundColor(fill)
    else {
        line.background =
            RippleDrawable(
                ColorStateList.valueOf(0x3351e5c4),
                ColorDrawable(if (fill == Panel) Color.TRANSPARENT else fill),
                null,
            )
        line.isFocusable = true
        line.setOnClickListener { click() }
    }
    return line
}

/** Получить подложку для символа направления. */
internal fun shade(accent: Int): Int =
    when (accent) {
        Sky -> 0xff1c3656.toInt()
        Amber -> 0xff3e322b.toInt()
        Rose -> 0xff402634.toInt()
        Mint -> 0xff203d40.toInt()
        else -> 0xff253349.toInt()
    }

/** Поместить символ категории в цветной квадрат слева от подписи. */
internal fun LinearLayout.tile(resource: Int, tint: Int) {
    val image = context.symbol(resource, tint)
    val pad = context.dp(7)
    image.setPadding(pad, pad, pad, pad)
    image.background = context.shape(shade(tint), 10, 0)
    add(image, context.dp(34), context.dp(34))
}

/** Связать подпись раздела и действие рядом с ней. */
internal fun LinearLayout.heading(title: String, action: TextView? = null) {
    val header = add(context.row(), top = if (action == null) 16 else 5)
    header.add(context.label(title, 16, Text, true), 0, weight = 1f)
    if (action != null) {
        action.maxWidth = context.dp(if (context.largeText) 144 else 166)
        header.add(action, Auto, left = 5)
    }
}

/** Выделить пояснение или ошибку, не полагаясь только на цвет. */
internal fun LinearLayout.notice(message: String, accent: Int = Sky): TextView {
    val box = add(context.row(), top = 10)
    box.background = context.shape(shade(accent), 12, 0)
    val pad = context.dp(12)
    box.setPadding(pad, pad, pad, pad)
    val glyph = if (accent == Amber || accent == Rose) R.drawable.ic_warn else R.drawable.ic_info
    box.add(context.symbol(glyph, accent), context.dp(18), context.dp(18))
    return box.add(context.label(message, 13, Text), 0, left = 9, weight = 1f)
}

/** Разместить несколько взаимоисключающих вариантов на одной панели. */
internal fun LinearLayout.segments(
    options: List<String>,
    current: Int,
    select: (Int) -> Unit,
): LinearLayout {
    val tabs = add(context.row(), top = 10)
    val pad = context.dp(4)
    tabs.setPadding(pad, pad, pad, pad)
    tabs.background = context.shape(0xff0b1523.toInt(), 12)
    /** Синхронизировать выбранное состояние с клавиатурой и средствами доступности. */
    fun activate(selected: Int) {
        for (index in options.indices) {
            val child = tabs.getChildAt(index) as TextView
            val active = selected == index
            child.isSelected = active
            child.setTextColor(if (active) Text else Soft)
            val color = if (active) Raised else Color.TRANSPARENT
            child.background =
                RippleDrawable(
                    ColorStateList.valueOf(0x3351e5c4),
                    context.shape(color, 9, 0),
                    context.shape(Color.WHITE, 9, 0),
                )
        }
        select(selected)
    }
    for ((index, title) in options.withIndex()) {
        val active = index == current
        val tab = context.button(title, color = if (active) Text else Soft) { activate(index) }
        tab.apply {
            minHeight = context.dp(42)
            isSelected = active
            textSize = 12f
            setPadding(pad, pad, pad, pad)
            val fill = if (active) Raised else Color.TRANSPARENT
            background =
                RippleDrawable(
                    ColorStateList.valueOf(0x3351e5c4),
                    context.shape(fill, 9, 0),
                    context.shape(Color.WHITE, 9, 0),
                )
        }
        tabs.add(tab, 0, weight = 1f)
    }
    return tabs
}

/** Анимировать только явный переход пользователя. Фоновые обновления сохраняют позицию. */
internal fun View.showSection() {
    if (!ValueAnimator.areAnimatorsEnabled()) return
    alpha = .5f
    translationY = context.dp(6).toFloat()
    animate().alpha(1f).translationY(0f).setDuration(170).start()
}

/** Оформить стандартные кнопки, прокрутку и списки защищённого системного диалога. */
internal fun Context.styleDialog(dialog: AlertDialog) {
    dialog.listView?.apply {
        divider = ColorDrawable(Border)
        dividerHeight = dp(1)
        selector = ColorDrawable(Raised)
    }
    dialog.findViewById<TextView>(android.R.id.message)?.apply {
        textSize = 15f
        setTextColor(Text)
        setLineSpacing(dp(2).toFloat(), 1f)
    }
    for (role in
        listOf(
            AlertDialog.BUTTON_NEGATIVE,
            AlertDialog.BUTTON_NEUTRAL,
            AlertDialog.BUTTON_POSITIVE,
        )) {
        val action = dialog.getButton(role) ?: continue
        styleDialogButton(action, role == AlertDialog.BUTTON_POSITIVE)
    }
}

/** Оставить удобную область нажатия и место для переноса подписи в системном окне. */
private fun Context.styleDialogButton(action: TextView, primary: Boolean) {
    val margin = dp(10)
    action.isAllCaps = false
    action.setSingleLine(false)
    action.maxLines = 3
    action.setTypeface(action.typeface, android.graphics.Typeface.BOLD)
    (action.layoutParams as? android.view.ViewGroup.MarginLayoutParams)?.apply {
        marginStart = dp(4)
        marginEnd = dp(4)
        topMargin = dp(5)
        bottomMargin = dp(5)
    }
    action.requestLayout()
    action.textSize = 13f
    action.minHeight = dp(48)
    action.minWidth = dp(84)
    action.gravity = Gravity.CENTER
    action.setTextColor(enabledColors(if (primary) Deep else Text))
    val fill = if (primary) Mint else Panel
    val normal = shape(fill, 10, if (primary) 0 else Outline)
    val states =
        android.graphics.drawable.StateListDrawable().apply {
            addState(intArrayOf(-android.R.attr.state_enabled), shape(Raised, 10, 0))
            addState(intArrayOf(), normal)
        }
    val ripple =
        RippleDrawable(ColorStateList.valueOf(0x3351e5c4), states, shape(Color.WHITE, 10, 0))
    action.background = android.graphics.drawable.InsetDrawable(ripple, 0, dp(3), 0, dp(2))
    action.setPadding(margin, dp(7), margin, dp(7))
}
