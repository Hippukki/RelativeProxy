// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

internal val Ink = Color(0xFF0D1523)
internal val Rail = Color(0xFF111B2B)
internal val Panel = Color(0xFF172233)
internal val Raised = Color(0xFF1B293D)
internal val Field = Color(0xFF101B2B)
internal val Line = Color(0xFF29384D)
internal val Outline = Color(0xFF35465F)
internal val Fore = Color(0xFFF3F7FF)
internal val Soft = Color(0xFFA9BAD1)
internal val Hint = Color(0xFF90A4BF)
internal val Mint = Color(0xFF54E6C6)
internal val Sky = Color(0xFF7DBAFF)
internal val Amber = Color(0xFFFFC585)
internal val Rose = Color(0xFFFFA59A)
internal val Deep = Color(0xFF052D28)
internal val Selected = Color(0xFF183839)
internal val Corners = RoundedCornerShape(16.dp)

private val Inter =
    FontFamily(
        Font(R.font.inter_regular, FontWeight.Normal),
        Font(R.font.inter_bold, FontWeight.Bold),
    )
private val Palette =
    darkColorScheme(
        primary = Mint,
        onPrimary = Deep,
        secondary = Sky,
        tertiary = Amber,
        error = Rose,
        background = Ink,
        onBackground = Fore,
        surface = Panel,
        onSurface = Fore,
        surfaceVariant = Raised,
        onSurfaceVariant = Soft,
        outline = Outline,
        outlineVariant = Line,
    )

/** Одна тема для приложения, сканера и журнала. Размер текста следует системному масштабу. */
@Composable
internal fun RelativeTheme(content: @Composable () -> Unit) {
    val type = remember {
        val base = TextStyle(fontFamily = Inter, fontSize = 14.sp, lineHeight = 20.sp)
        Typography(
            bodyLarge = base,
            bodyMedium = base,
            bodySmall = base.copy(fontSize = 12.sp),
            labelLarge = base.copy(fontWeight = FontWeight.Bold),
            titleLarge =
                base.copy(fontSize = 22.sp, lineHeight = 28.sp, fontWeight = FontWeight.Bold),
        )
    }
    MaterialTheme(colorScheme = Palette, typography = type) {
        CompositionLocalProvider(LocalContentColor provides Fore) {
            ProvideTextStyle(type.bodyLarge, content)
        }
    }
}

/** Заголовок с явным межстрочным интервалом для крупного системного шрифта. */
@Composable
internal fun Title(
    text: String,
    modifier: Modifier = Modifier,
    size: Int = 18,
    color: Color = Fore,
) =
    Text(
        text,
        modifier,
        color,
        fontSize = size.sp,
        fontWeight = FontWeight.Bold,
        lineHeight = (size + 5).sp,
    )

/** Подпись или пояснение с настраиваемым числом строк. */
@Composable
internal fun Caption(
    text: String,
    modifier: Modifier = Modifier,
    tone: Color = Soft,
    size: Int = 13,
    lines: Int = Int.MAX_VALUE,
) {
    if (text.length > 4096 && lines == Int.MAX_VALUE) {
        // Лицензии и полный список адресов могут превышать допустимую высоту одного Text.
        val parts =
            remember(text) {
                text
                    .lineSequence()
                    .flatMap { line -> line.ifEmpty { " " }.chunkedSequence(1024) }
                    .toList()
            }
        LazyColumn(modifier.fillMaxWidth().heightIn(max = 440.dp)) {
            items(parts) { Text(it, color = tone, fontSize = size.sp, lineHeight = (size + 5).sp) }
        }
    } else {
        Text(
            text,
            modifier,
            color = tone,
            fontSize = size.sp,
            lineHeight = (size + 5).sp,
            maxLines = lines,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

/** Показать векторную пиктограмму. Декоративные значки не получают отдельного названия. */
@Composable
internal fun Symbol(icon: Int, tone: Color = Mint, size: Int = 19, description: String? = null) =
    Icon(painterResource(icon), description, Modifier.size(size.dp), tint = tone)

/** Подложка пиктограммы в списке, окрашенная по типу направления. */
@Composable
internal fun Tile(icon: Int, tone: Color) {
    Box(
        Modifier.size(37.dp).clip(RoundedCornerShape(11.dp)).background(tone.copy(alpha = .11f)),
        contentAlignment = Alignment.Center,
    ) {
        Symbol(icon, tone, 20)
    }
}

/** Команда с названием для экранного диктора и отдельной областью нажатия. */
@Composable
internal fun IconAction(
    icon: Int,
    description: String,
    tone: Color = Soft,
    enabled: Boolean = true,
    action: () -> Unit,
) {
    IconButton(onClick = action, enabled = enabled, modifier = Modifier.size(44.dp)) {
        Symbol(icon, if (enabled) tone else Hint.copy(alpha = .5f), 20, description)
    }
}

/**
 * Главная кнопка, второстепенное действие и текстовая ссылка используют одинаковую область нажатия.
 */
@Composable
internal fun Action(
    label: String,
    modifier: Modifier = Modifier,
    icon: Int? = null,
    primary: Boolean = false,
    flat: Boolean = false,
    enabled: Boolean = true,
    tone: Color = if (primary) Deep else if (flat) Mint else Fore,
    fill: Color = if (primary) Mint else if (flat) Color.Transparent else Raised,
    action: () -> Unit,
) {
    val shape = RoundedCornerShape(11.dp)
    Surface(
        modifier = modifier.heightIn(min = 44.dp),
        onClick = action,
        enabled = enabled,
        shape = shape,
        color = if (enabled) fill else fill.copy(alpha = .42f),
        border = if (primary || flat) null else BorderStroke(1.dp, Outline),
    ) {
        Row(
            Modifier.padding(horizontal = if (flat) 6.dp else 12.dp, vertical = 9.dp),
            horizontalArrangement = Arrangement.spacedBy(7.dp, Alignment.CenterHorizontally),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            val color = if (enabled) tone else Hint
            if (icon != null) Symbol(icon, color, 17)
            Text(
                label,
                color = color,
                fontSize = 13.sp,
                lineHeight = 17.sp,
                fontWeight = FontWeight.Bold,
                textAlign = TextAlign.Center,
            )
        }
    }
}

/** Общая поверхность для связанных строк списка. */
@Composable
internal fun CardGroup(
    modifier: Modifier = Modifier,
    background: Color = Panel,
    content: @Composable ColumnScope.() -> Unit,
) {
    Surface(
        modifier.fillMaxWidth(),
        shape = Corners,
        border = BorderStroke(1.dp, Line),
        color = background,
    ) {
        Column(content = content)
    }
}

/** Разделитель между соседними строками карточки. */
@Composable internal fun DividerLine() = HorizontalDivider(color = Line)

/** Заголовок и действие, которое при нехватке места уходит на следующую строку. */
@Composable
internal fun Heading(text: String, trailing: (@Composable () -> Unit)? = null) {
    FlowRow(
        Modifier.fillMaxWidth().padding(top = 5.dp).heightIn(min = 36.dp),
        horizontalArrangement = Arrangement.SpaceBetween,
        itemVerticalAlignment = Alignment.CenterVertically,
    ) {
        Title(text)
        trailing?.invoke()
    }
}

/** Кликабельная строка с пояснением и переходом в следующую панель. */
@Composable
internal fun Entry(
    label: String,
    detail: String = "",
    icon: Int = R.drawable.ic_chev,
    tone: Color = Mint,
    enabled: Boolean = true,
    action: () -> Unit,
) {
    Row(
        Modifier.fillMaxWidth()
            .clickable(enabled = enabled, role = Role.Button, onClick = action)
            .padding(horizontal = 13.dp, vertical = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(11.dp),
    ) {
        Tile(icon, if (enabled) tone else Hint)
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
            Title(label, size = 14, color = if (enabled) Fore else Hint)
            if (detail.isNotEmpty()) Caption(detail)
        }
        Symbol(R.drawable.ic_chev, Hint, 15)
    }
}

/** Значение с подписью. При увеличенном шрифте используется одна колонка. */
@Composable
internal fun Property(label: String, value: String, tone: Color = Fore) {
    if (LocalDensity.current.fontScale > 1.22f) {
        Column(Modifier.fillMaxWidth().padding(horizontal = 13.dp, vertical = 9.dp)) {
            Caption(label)
            Title(value, size = 13, color = tone)
        }
        return
    }
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 13.dp, vertical = 11.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Caption(label, Modifier.weight(1f))
        Text(
            value,
            Modifier.weight(1.35f),
            color = tone,
            fontWeight = FontWeight.Bold,
            textAlign = TextAlign.End,
            fontSize = 13.sp,
            lineHeight = 18.sp,
        )
    }
}

/** Сообщение о состоянии с необязательным действием. */
@Composable
internal fun Notice(
    message: String,
    color: Color = Sky,
    label: String? = null,
    action: (() -> Unit)? = null,
) {
    Row(
        Modifier.fillMaxWidth()
            .clip(RoundedCornerShape(12.dp))
            .background(color.copy(alpha = .09f))
            .padding(horizontal = 12.dp, vertical = 9.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Symbol(
            if (color == Sky || color == Mint) R.drawable.ic_info else R.drawable.ic_warn,
            color,
            17,
        )
        FlowRow(
            Modifier.weight(1f),
            horizontalArrangement = Arrangement.SpaceBetween,
            itemVerticalAlignment = Alignment.CenterVertically,
        ) {
            Caption(message, tone = color)
            if (label != null && action != null) Action(label, flat = true, action = action)
        }
    }
}
