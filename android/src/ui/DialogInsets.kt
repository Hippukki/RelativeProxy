// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.graphics.Rect
import android.os.Build
import android.view.Gravity
import android.view.View
import android.view.WindowInsets

/**
 * Удержать действия формы в видимой области при показе клавиатуры. В обычном режиме размеры
 * определяет Android. Если окно осталось под клавиатурой, ограничить его высоту до скрытия
 * клавиатуры, сохранив прокрутку содержимого.
 */
internal fun AlertDialog.keepActionsVisible() {
    val dialogWindow = window ?: return
    val root = dialogWindow.decorView
    val initialHeight = dialogWindow.attributes.height
    val initialGravity = dialogWindow.attributes.gravity
    val initialOffset = dialogWindow.attributes.y
    val position = IntArray(2)
    val visible = Rect()
    var adjusted = false
    val margin = context.dp(6)

    /** Обработать и стандартное изменение размеров, и передачу только отступов клавиатуры. */
    fun fit() {
        if (!isShowing || !root.isAttachedToWindow || root.height <= 0) return
        root.getWindowVisibleDisplayFrame(visible)
        if (visible.isEmpty) return
        val params = dialogWindow.attributes
        if (!root.keyboardVisible(visible)) {
            if (!adjusted) return
            adjusted = false
            params.height = initialHeight
            params.gravity = initialGravity
            params.y = initialOffset
        } else {
            root.getLocationOnScreen(position)
            if (!adjusted && position[1] + root.height <= visible.bottom) return
            val height = visible.height() - margin * 2
            if (height <= 0 || adjusted && params.height == height) return
            adjusted = true
            params.height = height
            params.gravity = Gravity.TOP or Gravity.CENTER_HORIZONTAL
            params.y = margin
        }
        dialogWindow.attributes = params
    }

    root.viewTreeObserver.addOnGlobalLayoutListener { fit() }
    root.viewTreeObserver.addOnWindowFocusChangeListener { focused ->
        if (focused) root.post { fit() }
    }
}

/** Проверить видимость клавиатуры. На Android 10 доступно только изменение рабочей области. */
private fun View.keyboardVisible(frame: Rect): Boolean {
    if (Build.VERSION.SDK_INT >= 30)
        return rootWindowInsets?.isVisible(WindowInsets.Type.ime()) == true
    return frame.height() + context.dp(110) < resources.displayMetrics.heightPixels
}
