// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.SecureFlagPolicy
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

/**
 * Панель живёт до явного принятия или отмены. Вложенное подтверждение не уничтожает черновик.
 *
 * @property title Заголовок формы.
 * @property accept Подпись подтверждения или null для операции без подтверждения.
 * @property cancel Показывать ли явную кнопку отмены.
 * @property secure Ограничить снимки экрана на время показа формы и дочерних шагов.
 * @property commit Проверка и сохранение, возвращает true для закрытия формы.
 * @property content Поля текущего шага.
 */
internal class Sheet(
    val title: String,
    val accept: String?,
    val cancel: Boolean,
    val secure: Boolean,
    val commit: suspend () -> Boolean,
    val content: @Composable ColumnScope.() -> Unit,
) {
    val result = CompletableDeferred<Boolean>()
    var error by mutableStateOf("")
    var submitting by mutableStateOf(false)
    var position = 0
    var pending: Job? = null
}

/**
 * Стек форм на время Activity. Ссылки и пароли не сохраняются при уничтожении процесса.
 *
 * @property scope Область жизни действий, переживающая поворот главного окна.
 */
internal class Sheets(private val scope: CoroutineScope) {
    private val stack = mutableStateListOf<Sheet>()
    val current
        get() = stack.lastOrNull()

    val nested
        get() = stack.size > 1

    val sensitive
        get() = stack.any { it.secure }

    var writing by mutableStateOf(false)

    /**
     * Показать форму до принятия или отмены. Отмена вызывающей корутины закрывает дочерние панели.
     */
    suspend fun show(
        title: String,
        accept: String? = "Готово",
        cancel: Boolean = false,
        secure: Boolean = false,
        commit: suspend () -> Boolean = { true },
        content: @Composable ColumnScope.() -> Unit,
    ): Boolean {
        val sheet = Sheet(title, accept, cancel, secure, commit, content)
        stack += sheet
        return try {
            sheet.result.await()
        } finally {
            if (sheet in stack) dismiss(sheet)
        }
    }

    /** Снять вложенные формы, если родительский запрос отменён, например при отзыве разрешения. */
    fun dismiss(sheet: Sheet? = current) {
        if (sheet == null || sheet !in stack || writing) return
        while (stack.isNotEmpty()) {
            val removed = stack.removeAt(stack.lastIndex)
            removed.pending?.cancel()
            removed.result.complete(false)
            if (removed == sheet) break
        }
    }

    /** Запустить одну проверку и закрыть только исходную панель после успешного подтверждения. */
    fun accept(sheet: Sheet) {
        if (current !== sheet || sheet.submitting || writing) return
        sheet.error = ""
        sheet.submitting = true
        sheet.pending = scope.launch {
            try {
                if (sheet.commit() && current === sheet) {
                    stack.removeAt(stack.lastIndex)
                    sheet.result.complete(true)
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: Exception) {
                sheet.error = error.forUser()
            } finally {
                sheet.submitting = false
            }
        }
    }

    /** Запросить согласие на изменение настроек или состояния VPN. */
    suspend fun confirm(title: String, message: String, action: String = "Продолжить") =
        show(title, action, cancel = true, secure = true) { Notice(message, Amber) }

    /** Показать подробности с возможностью вернуться к родительской форме. */
    suspend fun info(title: String, message: String, secure: Boolean = false) {
        show(title, "Понятно", secure = secure) { Caption(message, tone = Fore, size = 14) }
    }

    /**
     * Выбор с поиском в виртуализированном списке. Идентификаторы не зависят от текста подписей.
     */
    suspend fun <T> choose(title: String, options: List<Pair<T, String>>, selected: T? = null): T? {
        var query by mutableStateOf("")
        var answer: T? = null
        show(title, "Закрыть") {
            if (options.size > 7) SearchInput(query, "Поиск") { query = it }
            val filtered =
                remember(query) { options.filter { it.second.contains(query.trim(), true) } }
            if (filtered.isEmpty()) Caption("Совпадений нет")
            else
                CardGroup(background = Field) {
                    LazyColumn(Modifier.heightIn(max = 360.dp)) {
                        items(filtered, key = { it.first.toString() }) { (key, text) ->
                            Row(
                                Modifier.fillMaxWidth()
                                    .clickable {
                                        answer = key
                                        dismiss()
                                    }
                                    .heightIn(min = 48.dp)
                                    .padding(horizontal = 13.dp, vertical = 10.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    text,
                                    Modifier.weight(1f),
                                    color = if (key == selected) Mint else Fore,
                                )
                                if (key == selected) Symbol(R.drawable.ic_check)
                            }
                        }
                    }
                }
        }
        return answer
    }
}

/** Исключения транспорта и хранилища не должны раскрывать URL подписки или данные авторизации. */
internal fun Exception.forUser() =
    if (this is DisplayIssue) message.orEmpty()
    else "Не удалось выполнить действие. Проверьте данные и повторите."

/** Отображать текущую форму поверх раздела. Заголовок и действия не прокручиваются с полями. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun SheetHost(host: Sheets) {
    val sheet = host.current ?: return
    val state =
        rememberModalBottomSheetState(
            skipPartiallyExpanded = true,
            confirmValueChange = { !host.writing },
        )
    val keyboard = LocalSoftwareKeyboardController.current
    LaunchedEffect(sheet) {
        keyboard?.hide()
        if (!state.isVisible) state.show()
    }
    ModalBottomSheet(
        onDismissRequest = { host.dismiss(sheet) },
        sheetState = state,
        containerColor = Color(0xFF131E2E),
        contentColor = Fore,
        scrimColor = Color(0xAD030914),
        shape = RoundedCornerShape(topStart = 23.dp, topEnd = 23.dp),
        dragHandle = { BottomSheetDefaults.DragHandle(Modifier.padding(0.dp), color = Hint) },
        properties =
            ModalBottomSheetProperties(
                securePolicy =
                    if (host.sensitive) SecureFlagPolicy.SecureOn else SecureFlagPolicy.Inherit,
                shouldDismissOnBackPress = !host.writing,
            ),
    ) {
        // При закрытии свайпом следующая панель должна снова раскрыться на всю высоту.
        key(sheet) {
            val scroll = rememberScrollState(sheet.position)
            var showFullTitle by remember { mutableStateOf(false) }
            DisposableEffect(sheet) { onDispose { sheet.position = scroll.value } }
            Column(Modifier.fillMaxWidth().imePadding().navigationBarsPadding()) {
                Row(
                    Modifier.fillMaxWidth()
                        .padding(start = if (host.nested) 5.dp else 18.dp, end = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    if (host.nested)
                        Box(Modifier.rotate(180f)) {
                            IconAction(R.drawable.ic_arrow, "Назад", enabled = !host.writing) {
                                host.dismiss()
                            }
                        }
                    Text(
                        sheet.title,
                        Modifier.weight(1f),
                        fontSize = 20.sp,
                        lineHeight = 25.sp,
                        fontWeight = FontWeight.Bold,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                        onTextLayout = { showFullTitle = it.hasVisualOverflow },
                    )
                    IconAction(R.drawable.ic_close, "Закрыть", enabled = !host.writing) {
                        host.dismiss()
                    }
                }
                Column(
                    Modifier.weight(1f, fill = false)
                        .fillMaxWidth()
                        .verticalScroll(scroll)
                        .padding(horizontal = 17.dp, vertical = 14.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    if (showFullTitle) Caption(sheet.title, tone = Fore)
                    sheet.content(this)
                }
                HorizontalDivider(color = Line)
                if (sheet.submitting || host.writing)
                    LinearProgressIndicator(Modifier.fillMaxWidth(), color = Mint)
                if (sheet.error.isNotBlank())
                    Caption(
                        sheet.error,
                        Modifier.padding(horizontal = 18.dp, vertical = 6.dp).semantics {
                            liveRegion = LiveRegionMode.Polite
                        },
                        Rose,
                    )
                Row(
                    Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 12.dp),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    if (sheet.cancel || sheet.accept == null)
                        Action("Отмена", Modifier.weight(1f), enabled = !host.writing) {
                            host.dismiss()
                        }
                    sheet.accept?.let { label ->
                        Action(
                            label,
                            Modifier.weight(1.55f),
                            primary = true,
                            enabled = !sheet.submitting && !host.writing,
                        ) {
                            keyboard?.hide()
                            host.accept(sheet)
                        }
                    }
                }
            }
        }
    }
}

/** Открыть список вариантов из поля с текущим значением. */
@Composable
internal fun Picker(label: String, value: String, enabled: Boolean = true, action: () -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(5.dp)) {
        Caption(label)
        Surface(
            onClick = action,
            enabled = enabled,
            shape = RoundedCornerShape(11.dp),
            color = Field,
            border = BorderStroke(1.dp, Outline),
        ) {
            Row(
                Modifier.fillMaxWidth()
                    .heightIn(min = 47.dp)
                    .padding(horizontal = 12.dp, vertical = 9.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(value, Modifier.weight(1f), color = if (enabled) Fore else Hint)
                Symbol(R.drawable.ic_chev, Hint, 16)
            }
        }
    }
}
