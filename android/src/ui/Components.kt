// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle

/** Поля с секретами не попадают в Bundle. Черновики принадлежат конкретной панели. */
@Composable
internal fun Input(
    label: String,
    value: String,
    hint: String = "",
    secret: Boolean = false,
    lines: Int = 1,
    limit: Int = 8192,
    type: KeyboardType = if (secret) KeyboardType.Password else KeyboardType.Text,
    revealable: Boolean = false,
    onValue: (String) -> Unit,
) {
    var reveal by remember { mutableStateOf(false) }
    val focused = LocalWindowInfo.current.isWindowFocused
    LaunchedEffect(focused) { if (!focused) reveal = false }
    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        if (label.isNotBlank()) Caption(label, tone = Fore)
        OutlinedTextField(
            value,
            { if (it.length <= limit) onValue(it) },
            modifier =
                Modifier.fillMaxWidth().semantics { contentDescription = label.ifEmpty { hint } },
            singleLine = lines == 1,
            minLines = lines,
            maxLines = if (lines == 1) 1 else 8,
            shape = RoundedCornerShape(11.dp),
            placeholder =
                if (hint.isEmpty()) null
                else {
                    { Caption(hint, tone = Hint) }
                },
            keyboardOptions = KeyboardOptions(keyboardType = type, autoCorrectEnabled = false),
            visualTransformation =
                if (secret && (!reveal || !focused)) PasswordVisualTransformation()
                else VisualTransformation.None,
            trailingIcon =
                if (!revealable) null
                else {
                    {
                        TextButton(onClick = { reveal = !reveal }) {
                            Text(if (reveal) "Скрыть" else "Показать", fontSize = 12.sp)
                        }
                    }
                },
            colors =
                OutlinedTextFieldDefaults.colors(
                    unfocusedContainerColor = Field,
                    focusedContainerColor = Field,
                    focusedBorderColor = Mint,
                    unfocusedBorderColor = Outline,
                    focusedTextColor = Fore,
                    unfocusedTextColor = Fore,
                ),
        )
    }
}

/** Вся строка переключает настройку и доступна как единый элемент TalkBack. */
@Composable
internal fun SwitchRow(
    label: String,
    checked: Boolean,
    detail: String = "",
    enabled: Boolean = true,
    change: (Boolean) -> Unit,
) {
    Row(
        Modifier.fillMaxWidth()
            .heightIn(min = 50.dp)
            .toggleable(checked, enabled = enabled, role = Role.Switch, onValueChange = change),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Column(Modifier.weight(1f)) {
            Text(label, color = if (enabled) Fore else Hint)
            if (detail.isNotEmpty()) Caption(detail)
        }
        Switch(checked, null, enabled = enabled, modifier = Modifier.scale(.85f))
    }
}

/** Переместить подсветку между вариантами, не меняя размеры текста. */
@Composable
internal fun Segments(labels: List<String>, index: Int, select: (Int) -> Unit) {
    BoxWithConstraints(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(13.dp)).background(Rail).padding(4.dp)
    ) {
        val width = maxWidth / labels.size
        val x by animateDpAsState(width * index, tween(200), label = "Положение вкладки")
        Box(
            Modifier.matchParentSize()
                .wrapContentWidth(Alignment.Start)
                .offset { androidx.compose.ui.unit.IntOffset(x.roundToPx(), 0) }
                .width(width)
                .clip(RoundedCornerShape(10.dp))
                .background(Selected)
        )
        Row(Modifier.selectableGroup(), verticalAlignment = Alignment.CenterVertically) {
            labels.forEachIndexed { i, label ->
                Box(
                    Modifier.weight(1f)
                        .clip(RoundedCornerShape(10.dp))
                        .selectable(i == index, role = Role.Tab) { select(i) }
                        .heightIn(min = 42.dp)
                        .padding(horizontal = 3.dp, vertical = 5.dp),
                    contentAlignment = Alignment.Center,
                ) {
                    Text(
                        label,
                        color = if (i == index) Mint else Soft,
                        fontSize = 12.sp,
                        fontWeight = FontWeight.Bold,
                        textAlign = TextAlign.Center,
                        lineHeight = 16.sp,
                    )
                }
            }
        }
    }
}

/** Очистка оставляет поле активным. Клавиша поиска может завершить ввод без сброса фильтра. */
@Composable
internal fun SearchInput(
    value: String,
    hint: String,
    onSearch: (() -> Unit)? = null,
    onChange: (String) -> Unit,
) {
    BasicTextField(
        value,
        onValueChange = onChange,
        modifier =
            Modifier.fillMaxWidth()
                .heightIn(min = 46.dp)
                .background(Field, RoundedCornerShape(11.dp))
                .border(1.dp, Outline, RoundedCornerShape(11.dp))
                .semantics { contentDescription = hint }
                .padding(horizontal = 12.dp),
        cursorBrush = SolidColor(Mint),
        singleLine = true,
        keyboardOptions =
            if (onSearch == null) KeyboardOptions.Default
            else KeyboardOptions(imeAction = ImeAction.Search),
        keyboardActions =
            if (onSearch == null) KeyboardActions.Default
            else KeyboardActions(onSearch = { onSearch() }),
        textStyle = LocalTextStyle.current.copy(color = Fore, fontSize = 13.sp),
        decorationBox = { content ->
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(9.dp),
            ) {
                Symbol(R.drawable.ic_search, Soft, 16)
                Box(Modifier.weight(1f)) {
                    if (value.isEmpty()) Caption(hint, tone = Hint, lines = 1)
                    content()
                }
                if (value.isNotEmpty())
                    IconAction(R.drawable.ic_close, "Очистить поиск") { onChange("") }
            }
        },
    )
}

/** Периодическое чтение архива и часов приостанавливается, когда экран больше не виден. */
@Composable
internal fun <T> whileVisible(
    initial: T,
    vararg keys: Any?,
    read: suspend MutableState<T>.() -> Unit,
): State<T> {
    val owner = LocalLifecycleOwner.current
    val state = remember { mutableStateOf(initial) }
    LaunchedEffect(owner, *keys) {
        owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) { state.read() }
    }
    return state
}
