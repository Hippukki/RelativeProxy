// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp

/** Цвет всегда из локальной палитры. */
private val GroupColor.tone
    get() = Color(android.graphics.Color.parseColor(hex))

/** Все пути Lucide имеют область 24 × 24. Повторный замер задержки не пересоздаёт геометрию. */
@Composable
private fun GroupSymbol(icon: GroupIcon, color: Color) {
    val path = remember(icon) { PathParser().parsePathString(icon.path).toPath() }
    Canvas(Modifier.size(22.dp)) {
        scale(size.width / 24f, pivot = Offset.Zero) {
            drawPath(
                path,
                color,
                style = Stroke(width = 1.8f, cap = StrokeCap.Round, join = StrokeJoin.Round),
            )
        }
    }
}

/** Одинаковое оформление группы в списках, подробностях и предварительном просмотре. */
@Composable
internal fun GroupBadge(style: GroupStyle) {
    val tone = style.color.tone
    Box(
        Modifier.size(37.dp).clip(RoundedCornerShape(11.dp)).background(tone.copy(alpha = .13f)),
        contentAlignment = Alignment.Center,
    ) {
        GroupSymbol(style.icon, tone)
    }
}

/** Рекомендация пересчитывается только при изменении полей формы. */
@Composable
internal fun Client.AppearanceButton(
    fields: GroupConditions?,
    choice: GroupChoice,
    change: (GroupChoice) -> Unit,
) {
    val auto by remember(fields) {
        derivedStateOf {
            if (fields == null) groupStyles.automatic("", emptySequence(), true)
            else
                with(fields) {
                    val members =
                        services.asSequence() + domains.lineSequence() + windows + applications
                    groupStyles.automatic(name, members, false)
                }
        }
    }
    val style = groupStyles.resolve(auto, choice)
    Row(
        Modifier.fillMaxWidth()
            .clip(Corners)
            .background(Field)
            .clickable(role = Role.Button) {
                launch { chooseStyle(auto, choice)?.let(change) }
            }
            .padding(12.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        GroupBadge(style)
        Column(Modifier.weight(1f)) {
            Text("Оформление группы", fontWeight = FontWeight.Bold)
            val symbol = style.icon.name
            val tone = style.color.name
            Caption(
                when {
                    choice.icon == null && choice.color == null -> "Авто · $symbol · $tone"
                    choice.icon == null -> "$symbol (авто) · $tone"
                    choice.color == null -> "$symbol · $tone (авто)"
                    else -> "$symbol · $tone"
                }
            )
        }
        Symbol(R.drawable.ic_chev, Hint, 14)
    }
}

/** Вложенный черновик не меняет ни исходный маршрут, ни форму при отмене. */
private suspend fun Client.chooseStyle(auto: GroupStyle, initial: GroupChoice): GroupChoice? {
    var draft by mutableStateOf(initial)
    var query by mutableStateOf("")
    val accepted =
        sheets.show(
            "Оформление группы",
            cancel = true,
            secure = true,
            fullScreen = true,
            scrollContent = true,
        ) {
            val style = groupStyles.resolve(auto, draft)
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                GroupBadge(style)
                Column(Modifier.weight(1f)) {
                    Text(style.icon.name, fontWeight = FontWeight.Bold)
                    Caption(style.color.name)
                }
                Action("Сбросить", flat = true) {
                    draft = GroupChoice()
                    query = ""
                }
            }
            Heading(if (draft.color == null) "Цвет · Авто" else "Цвет") {
                Action("Авто", flat = true) { draft = draft.copy(color = null) }
            }
            FlowRow {
                groupStyles.colors.values.forEach { color ->
                    StyleOption(
                        color.name,
                        style.color == color,
                        { draft = draft.copy(color = color.id) },
                    ) {
                        Box(Modifier.size(24.dp).background(color.tone, CircleShape))
                        if (style.color == color) Symbol(R.drawable.ic_check, Ink, 15)
                    }
                }
            }
            Heading(if (draft.icon == null) "Значок · Авто" else "Значок") {
                Action("Авто", flat = true) { draft = draft.copy(icon = null) }
            }
            SearchInput(query, "Поиск значка") { query = it.take(64) }
            val matches =
                remember(query) {
                    groupStyles.icons.values.filter {
                        it.name.contains(query.trim(), true) || it.id.contains(query.trim(), true)
                    }
                }
            if (matches.isEmpty()) Caption("Значки не найдены")
            FlowRow {
                matches.forEach { icon ->
                    StyleOption(
                        icon.name,
                        style.icon == icon,
                        { draft = draft.copy(icon = icon.id) },
                    ) {
                        GroupSymbol(icon, style.color.tone)
                    }
                }
            }
        }
    return if (accepted) draft else null
}

/** Отметка видна без различения цветов и озвучивается TalkBack. */
@Composable
private fun StyleOption(
    label: String,
    active: Boolean,
    pick: () -> Unit,
    content: @Composable BoxScope.() -> Unit,
) {
    val shape = RoundedCornerShape(11.dp)
    Box(
        Modifier.size(48.dp)
            .semantics {
                contentDescription = label
                selected = active
            }
            .clickable(role = Role.Button, onClick = pick)
            .padding(3.dp)
            .background(Raised, shape)
            .border(if (active) 2.dp else 1.dp, if (active) Mint else Line, shape),
        contentAlignment = Alignment.Center,
        content = content,
    )
}
