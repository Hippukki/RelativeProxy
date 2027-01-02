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
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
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
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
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
 * @property fullScreen Развернуть длинный редактор или поиск на всю доступную высоту.
 * @property scrollContent Прокручивать форму целиком. Списки с собственным поиском управляют прокруткой сами.
 * @property compact Показать короткий вопрос или сообщение в центре окна.
 * @property commit Проверка и сохранение, возвращает true для закрытия формы.
 * @property content Поля текущего шага.
 */
internal class Sheet(
    val title: String,
    val accept: String?,
    val cancel: Boolean,
    val secure: Boolean,
    val fullScreen: Boolean,
    val scrollContent: Boolean,
    val compact: Boolean,
    val commit: suspend () -> Boolean,
    val content: @Composable ColumnScope.() -> Unit,
) {
    val result = CompletableDeferred<Boolean>()
    var error by mutableStateOf("")
    var submitting by mutableStateOf(false)
    val stateKey = newId()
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

    val openKeys
        get() = stack.map { it.stateKey }

    val nested
        get() = stack.size > 1

    val sensitive
        get() = stack.any { it.secure }

    var writing by mutableStateOf(false)
    val feedback = SnackbarHostState()

    /**
     * Показать форму до принятия или отмены. Отмена вызывающей корутины закрывает дочерние панели.
     */
    suspend fun show(
        title: String,
        accept: String? = "Готово",
        cancel: Boolean = false,
        secure: Boolean = false,
        commit: suspend () -> Boolean = { true },
        fullScreen: Boolean = false,
        scrollContent: Boolean = !fullScreen,
        compact: Boolean = false,
        content: @Composable ColumnScope.() -> Unit,
    ): Boolean {
        val sheet =
            Sheet(title, accept, cancel, secure, fullScreen, scrollContent, compact, commit, content)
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

    /** Показать длинное имя без уменьшения высоты списка при открытой клавиатуре. */
    fun revealTitle(sheet: Sheet) {
        if (sheet === current && !writing) scope.launch { info("Полное название", sheet.title) }
    }

    /** Запросить согласие на изменение настроек или состояния VPN. */
    suspend fun confirm(title: String, message: String, action: String = "Продолжить") =
        show(title, action, cancel = true, secure = true, compact = shortMessage(message)) {
            MessageBlocks(message, warning = true)
        }

    /** Показать подробности с возможностью вернуться к родительской форме. */
    suspend fun info(title: String, message: String, secure: Boolean = false) {
        show(title, "Понятно", secure = secure, compact = shortMessage(message)) {
            MessageBlocks(message, warning = false)
        }
    }

    /**
     * Выбор с поиском в виртуализированном списке. Идентификаторы не зависят от текста подписей.
     */
    suspend fun <T> choose(title: String, options: List<Pair<T, String>>, selected: T? = null): T? {
        var query by mutableStateOf("")
        var answer: T? = null
        val searchable = options.size > 7
        show(title, "Закрыть", fullScreen = searchable) {
            if (searchable) SearchInput(query, "Поиск") { query = it }
            val filtered =
                remember(query) { options.filter { it.second.contains(query.trim(), true) } }
            if (filtered.isEmpty()) Caption("Совпадений нет. Измените запрос.")
            else {
                val listArea =
                    if (searchable) Modifier.weight(1f)
                    else Modifier.heightIn(max = 360.dp)
                Surface(listArea.fillMaxWidth(), shape = Corners, color = Field) {
                    key(query) {
                        LazyColumn(contentPadding = PaddingValues(5.dp)) {
                            items(filtered, key = { it.first.toString() }) { (id, text) ->
                                ChoiceRow(text, id == selected) {
                                    answer = id
                                    dismiss()
                                }
                            }
                        }
                    }
                }
            }
        }
        return answer
    }
}

/** Размер и число строк ограничивают только выбор представления. Текст остаётся полным. */
private fun shortMessage(message: String) = message.length <= 240 && message.count { it == '\n' } <= 2

/** Сохранять отдельные абзацы, а очень длинные документы отдавать виртуализированному Caption. */
@Composable
private fun MessageBlocks(message: String, warning: Boolean) {
    val blocks =
        remember(message) {
            if (message.length > 4096) listOf(message)
            else message.split("\n\n").filter { it.isNotBlank() }
        }
    blocks.forEachIndexed { index, text ->
        if (warning && (index > 0 || blocks.size == 1)) Notice(text, Amber)
        else Caption(text, tone = Fore, size = 14)
    }
}

/** Выделять выбранное значение и галочкой, и цветом для всех списков настроек. */
@Composable
private fun ChoiceRow(label: String, active: Boolean, onClick: () -> Unit) {
    Surface(
        onClick = onClick,
        shape = RoundedCornerShape(12.dp),
        color = if (active) Selected else Color.Transparent,
    ) {
        Row(
            Modifier.fillMaxWidth().heightIn(min = 48.dp).padding(horizontal = 12.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text(label, Modifier.weight(1f), color = if (active) Mint else Fore, lineHeight = 20.sp)
            if (active) Symbol(R.drawable.ic_check, description = "Выбрано")
        }
    }
}

/** Короткие сообщения видны поверх той формы, из которой запущена операция. */
@Composable
internal fun Feedback(host: Sheets, modifier: Modifier = Modifier) {
    SnackbarHost(host.feedback, modifier) {
        Snackbar(
            snackbarData = it,
            shape = Corners,
            containerColor = Raised,
            contentColor = Fore,
            dismissActionContentColor = Mint,
        )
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
    // После возврата восстанавливаются и вложенные списки, а не только прокрутка всей формы.
    val states = rememberSaveableStateHolder()
    val tracked = remember { mutableSetOf<String>() }
    val keys = host.openKeys
    SideEffect {
        for (closed in tracked - keys.toSet()) states.removeState(closed)
        tracked.retainAll(keys)
        tracked.add(sheet.stateKey)
    }
    val policy = if (host.sensitive) SecureFlagPolicy.SecureOn else SecureFlagPolicy.Inherit
    if (sheet.fullScreen || sheet.compact) {
        Dialog(
            onDismissRequest = { host.dismiss(sheet) },
            properties =
                DialogProperties(
                    dismissOnBackPress = !host.writing,
                    dismissOnClickOutside = !host.writing && !sheet.fullScreen,
                    securePolicy = policy,
                    usePlatformDefaultWidth = false,
                    decorFitsSystemWindows = false,
                ),
        ) {
            val full = sheet.fullScreen
            Box(
                Modifier.fillMaxSize()
                    .then(if (full) Modifier.background(Ink) else Modifier.padding(18.dp))
                    .safeDrawingPadding(),
                contentAlignment = Alignment.Center,
            ) {
                Surface(
                    modifier = Modifier.widthIn(max = if (full) 640.dp else 410.dp).fillMaxWidth(),
                    shape = RoundedCornerShape(if (full) 0.dp else 22.dp),
                    color = if (full) Ink else Panel,
                    contentColor = Fore,
                ) {
                    states.SaveableStateProvider(sheet.stateKey) { SheetBody(host, sheet) }
                }
                Feedback(host, Modifier.align(Alignment.BottomCenter))
            }
        }
        return
    }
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
                securePolicy = policy,
                shouldDismissOnBackPress = !host.writing,
            ),
    ) {
        Box {
            states.SaveableStateProvider(sheet.stateKey) { SheetBody(host, sheet) }
            Feedback(host, Modifier.align(Alignment.TopCenter))
        }
    }
}

/** Одна форма для панели, диалога и полного экрана. Черновики принадлежат стеку Sheets. */
@Composable
private fun SheetBody(host: Sheets, sheet: Sheet) {
    key(sheet) {
        val scroll = rememberScrollState()
        var showFullTitle by remember { mutableStateOf(false) }
        val full = sheet.fullScreen
        val back = host.nested || full
        val frame = if (full) Modifier.fillMaxHeight() else Modifier
        Column(frame.fillMaxWidth().imePadding().navigationBarsPadding()) {
            Row(
                Modifier.fillMaxWidth()
                    .padding(start = if (back) 5.dp else 18.dp, end = 10.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (back)
                    Box(Modifier.rotate(180f)) {
                        IconAction(R.drawable.ic_arrow, "Назад", enabled = !host.writing) {
                            host.dismiss(sheet)
                        }
                    }
                Text(
                    sheet.title,
                    Modifier.weight(1f).then(
                        if (showFullTitle && !sheet.scrollContent)
                            Modifier.clickable(onClickLabel = "Показать полное название") {
                                host.revealTitle(sheet)
                            }
                        else Modifier
                    ),
                    fontSize = 20.sp,
                    lineHeight = 25.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                    onTextLayout = { showFullTitle = it.hasVisualOverflow },
                )
                if (!full)
                    IconAction(R.drawable.ic_close, "Закрыть", enabled = !host.writing) {
                        host.dismiss(sheet)
                    }
                else Spacer(Modifier.size(44.dp))
            }
            Column(
                Modifier.weight(1f, fill = full)
                    .fillMaxWidth()
                    .then(if (sheet.scrollContent) Modifier.verticalScroll(scroll) else Modifier)
                    .padding(horizontal = 17.dp, vertical = 14.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                if (showFullTitle && sheet.scrollContent) Caption(sheet.title, tone = Fore)
                sheet.content(this)
            }
            HorizontalDivider(color = Line)
            if (sheet.submitting || host.writing)
                LinearProgressIndicator(Modifier.fillMaxWidth(), color = Mint)
            if (sheet.error.isNotBlank())
                Caption(
                    sheet.error,
                    Modifier.heightIn(max = 96.dp).verticalScroll(rememberScrollState())
                        .padding(horizontal = 18.dp, vertical = 6.dp).semantics {
                        liveRegion = LiveRegionMode.Polite
                    },
                    Rose,
                )
            SheetActions(host, sheet)
        }
    }
}

/** Разместить команды так, чтобы они оставались доступны при крупном шрифте. */
@Composable
private fun SheetActions(host: Sheets, sheet: Sheet) {
    val keyboard = LocalSoftwareKeyboardController.current
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 12.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (sheet.cancel || sheet.accept == null)
            Action("Отмена", Modifier.weight(1f), enabled = !host.writing) {
                host.dismiss(sheet)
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

/** Открыть список вариантов из поля с текущим значением. */
@Composable
internal fun Picker(label: String, value: String, enabled: Boolean = true, action: () -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(5.dp)) {
        Caption(label)
        Surface(
            onClick = action,
            enabled = enabled,
            shape = RoundedCornerShape(14.dp),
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
                Box(Modifier.rotate(90f)) { Symbol(R.drawable.ic_chev, Hint, 17) }
            }
        }
    }
}
