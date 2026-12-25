// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.content.res.ColorStateList
import android.graphics.*
import android.graphics.drawable.*
import android.os.Build
import android.view.*
import android.widget.*
import kotlin.math.*

/** Основной фон. */
const val Ink = 0xff0c121e.toInt()

/** Фон панели. */
const val Panel = 0xff151f2f.toInt()

/** Цвет контура. */
const val Border = 0xff29384c.toInt()

/** Цвет основного действия. */
const val Mint = 0xff40eec5.toInt()

/** Основной цвет текста. */
const val Text = 0xfff4f8ff.toInt()

/** Цвет пояснений. */
const val Soft = 0xffb2c2d7.toInt()

/** Цвет подсказок. */
const val Hint = 0xff93a7c0.toInt()

/** Цвет ошибки. */
const val Rose = 0xffff98a7.toInt()

/** Цвет текста на ярком фоне. */
const val Deep = 0xff052c2c.toInt()

/** Фон выбранной строки. */
const val Selected = 0xff153e3d.toInt()

/** Заполнение доступного размера. */
const val Full = -1

/** Размер по содержимому. */
const val Auto = -2

/**
 * Перевести независимые от плотности единицы в пиксели.
 *
 * @param n Размер в dp.
 * @return Округлённое число пикселей.
 */
fun Context.dp(n: Int) = (n * resources.displayMetrics.density).roundToInt()

/**
 * Создать скруглённый фон.
 *
 * @param c Цвет заливки.
 * @param radius Радиус углов в dp.
 * @param stroke Цвет контура или ноль.
 * @return Фон элемента.
 */
fun Context.shape(c: Int = Panel, radius: Int = 16, stroke: Int = Border) =
    GradientDrawable().apply {
        cornerRadius = dp(radius).toFloat()
        setColor(c)
        if (stroke != 0) setStroke(dp(1), stroke)
    }

/**
 * Создать вертикальный контейнер.
 *
 * @return Колонка элементов.
 */
fun Context.column() = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }

/**
 * Создать горизонтальный контейнер.
 *
 * @return Строка с выравниванием по центру.
 */
fun Context.row() = LinearLayout(this).apply { gravity = Gravity.CENTER_VERTICAL }

/**
 * Разместить дочерний элемент.
 *
 * @param T Тип элемента.
 * @param v Добавляемый элемент.
 * @param w Ширина.
 * @param h Высота.
 * @param top Верхний отступ в dp.
 * @param left Левый отступ в dp.
 * @param weight Вес при распределении места.
 * @return Размещённый элемент.
 */
fun <T : View> LinearLayout.add(
    v: T,
    w: Int = Full,
    h: Int = Auto,
    top: Int = 0,
    left: Int = 0,
    weight: Float = 0f,
): T {
    addView(
        v,
        LinearLayout.LayoutParams(w, h, weight).apply {
            topMargin = context.dp(top)
            leftMargin = context.dp(left)
        },
    )
    return v
}

/**
 * Создать текстовую подпись.
 *
 * @param value Содержимое.
 * @param size Размер шрифта.
 * @param c Цвет текста.
 * @param strong Признак выделения.
 * @return Настроенная подпись.
 */
fun Context.label(value: String, size: Int = 14, c: Int = Soft, strong: Boolean = false) =
    TextView(this).apply {
        text = value
        textSize = size.toFloat()
        setTextColor(c)
        setLineSpacing(dp(2).toFloat(), 1f)
        if (strong) typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
    }

/**
 * Настроить фон, фокус и реакцию на нажатие.
 *
 * @param v Элемент управления.
 * @param fill Цвет заливки.
 * @param outline Цвет контура.
 * @param action Действие при нажатии.
 */
fun Context.pressable(v: View, fill: Int, outline: Int, action: () -> Unit) {
    v.background =
        RippleDrawable(ColorStateList.valueOf(0x3340eec5), shape(fill, 14, outline), null)
    v.isClickable = true
    v.isFocusable = true
    v.setOnClickListener { action() }
}

/**
 * Создать кнопку с доступной для чтения подписью.
 *
 * @param title Надпись.
 * @param primary Признак основного действия.
 * @param color Цвет текста.
 * @param click Обработчик нажатия.
 * @return Текстовый элемент с ролью кнопки.
 */
fun Context.button(
    title: String,
    primary: Boolean = false,
    color: Int = if (primary) Deep else Text,
    click: () -> Unit,
): TextView {
    val v = label(title, if (primary) 17 else 15, color, true)
    v.gravity = Gravity.CENTER
    v.minHeight = dp(if (primary) 55 else 48)
    v.setPadding(dp(10), dp(10), dp(10), dp(10))
    pressable(v, if (primary) Mint else Panel, if (primary) 0 else Border, click)
    v.accessibilityDelegate =
        object : View.AccessibilityDelegate() {
            /**
             * Указать роль кнопки для средств доступности.
             *
             * @param host Элемент интерфейса.
             * @param info Сведения об элементе.
             */
            override fun onInitializeAccessibilityNodeInfo(
                host: View,
                info: android.view.accessibility.AccessibilityNodeInfo,
            ) {
                super.onInitializeAccessibilityNodeInfo(host, info)
                info.className = "android.widget.Button"
            }
        }
    return v
}

/**
 * Открыть диалог с защитой содержимого от снимков экрана.
 *
 * @param builder Настройки диалога.
 * @return Открытый диалог.
 */
fun Activity.secureDialog(builder: AlertDialog.Builder): AlertDialog {
    val d = builder.create()
    d.window?.apply {
        addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        setBackgroundDrawable(shape(Panel, 22, Border))
    }
    d.show()
    return d
}

/**
 * Учесть системные панели, вырезы и клавиатуру.
 *
 * @param view Корневой элемент экрана.
 */
fun Activity.insets(view: View) {
    if (Build.VERSION.SDK_INT >= 30) {
        window.setDecorFitsSystemWindows(false)
        view.setOnApplyWindowInsetsListener { v, i ->
            val edges =
                i.getInsets(
                    WindowInsets.Type.systemBars() or
                        WindowInsets.Type.displayCutout() or
                        WindowInsets.Type.ime()
                )
            v.setPadding(edges.left, edges.top, edges.right, edges.bottom)
            i
        }
    }
}
