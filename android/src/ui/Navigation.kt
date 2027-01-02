// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsFocusedAsState
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Управление разделами. VPN, пропуски архива и ввод в формах живут независимо от анимации. */
@Composable
internal fun ClientScreen(client: Client) {
    val page = client.page
    val sheets = client.sheets
    val focus = LocalFocusManager.current
    var searching by remember(page) { mutableStateOf(false) }
    val pages = rememberSaveableStateHolder()
    val globe by
        produceState<GlobeLayer?>(null) {
            value =
                withContext(Dispatchers.Default) {
                    client.context.assets.open("globe.txt").bufferedReader().use {
                        GlobeLayer(Globe(it))
                    }
                }
        }
    BackHandler(enabled = page != Section.Home && sheets.current == null) {
        client.go(Section.Home)
    }
    Box(
        Modifier.fillMaxSize().background(Ink).safeDrawingPadding(),
        contentAlignment = Alignment.TopCenter,
    ) {
        Column(Modifier.widthIn(max = 640.dp).fillMaxHeight()) {
            if (page != Section.Profiles || !searching) Header(client)
            when {
                !client.loaded ->
                    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                        CircularProgressIndicator()
                    }
                client.unavailable -> VaultError(client)
                else -> {
                    AnimatedContent(
                        targetState = page,
                        modifier = Modifier.weight(1f),
                        transitionSpec = {
                            val sign = if (targetState.ordinal > initialState.ordinal) 1 else -1
                            (fadeIn(tween(165)) +
                                    slideInHorizontally(tween(165)) { it / 32 * sign })
                                .togetherWith(fadeOut(tween(100)))
                        },
                        label = "Раздел",
                    ) { section ->
                        pages.SaveableStateProvider(section.name) {
                            when (section) {
                                Section.Home -> HomeScreen(client, globe)
                                Section.Profiles ->
                                    ProfilesScreen(client, searching) { searching = it }
                                Section.Routes -> RoutesScreen(client)
                                Section.Traffic -> TrafficScreen(client)
                            }
                        }
                    }
                    Navigation(page) { section ->
                        if (searching) focus.clearFocus()
                        client.go(section)
                    }
                }
            }
        }
        if (sheets.current == null)
            Feedback(sheets, Modifier.align(Alignment.BottomCenter).padding(bottom = 70.dp))
        if (sheets.writing && sheets.current == null)
            LinearProgressIndicator(Modifier.fillMaxWidth(), color = Mint, trackColor = Rail)
    }
    SheetHost(sheets)
}

/** Не заменять недоступное хранилище пустым профилем при ошибке чтения. */
@Composable
private fun VaultError(client: Client) {
    Column(
        Modifier.verticalScroll(rememberScrollState()).padding(18.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        Title("Хранилище недоступно")
        Notice(
            "Не удалось проверить сохранённые настройки. Повторите чтение после разблокировки устройства. Сброс удалит профили и правила.",
            Amber,
        )
        Action("Повторить чтение", Modifier.fillMaxWidth(), primary = true) { client.reload() }
        if (client.status.running)
            Action("Отключить VPN", Modifier.fillMaxWidth()) { client.disconnect() }
        Action("Сбросить данные", Modifier.fillMaxWidth(), tone = Rose) {
            client.launch { client.reset() }
        }
    }
}

/** Показать доступные команды открытого раздела. */
@Composable
private fun Header(client: Client) {
    val page = client.page
    Row(
        Modifier.fillMaxWidth().padding(start = 17.dp, end = 12.dp).heightIn(min = 63.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (page == Section.Home && LocalDensity.current.fontScale < 1.45f) {
            Image(painterResource(R.drawable.mark), null, Modifier.size(27.dp))
            Spacer(Modifier.width(9.dp))
        }
        Title(
            if (page == Section.Home) "Relative Proxy" else page.title,
            Modifier.weight(1f),
            if (page == Section.Home) 18 else 22,
        )
        if (!client.loaded) return@Row
        if (!client.unavailable && (page == Section.Home || page == Section.Routes))
            IconAction(R.drawable.ic_search, "Проверить маршрут") {
                client.launch { client.inspect() }
            }
        if (client.unavailable || page == Section.Home) {
            IconAction(R.drawable.ic_dots, "Настройки и действия") {
                client.launch { client.settings() }
            }
        } else if (page == Section.Traffic) {
            IconAction(R.drawable.ic_refresh, "Обновить статистику") { client.refreshTraffic++ }
        } else {
            val profiles = page == Section.Profiles
            val label = if (profiles) "Добавить подключение" else "Добавить группу сервисов"
            IconButton(
                onClick = {
                    client.launch {
                        if (profiles) client.addConnection() else client.editGroup()
                    }
                }
            ) {
                Symbol(R.drawable.ic_plus, Mint, 24, label)
            }
        }
    }
}

/** Переключать разделы. Узкая панель сохраняет полные названия для TalkBack. */
@Composable
private fun Navigation(current: Section, select: (Section) -> Unit) {
    DividerLine()
    BoxWithConstraints(
        Modifier.fillMaxWidth().background(Rail).padding(horizontal = 4.dp, vertical = 6.dp)
    ) {
        val compact = maxWidth.value < 347f * LocalDensity.current.fontScale
        val widths = listOf(.20f, .33f, .27f, .20f)
        val center = maxWidth * (widths.take(current.ordinal).sum() + widths[current.ordinal] / 2)
        val left by animateDpAsState(center - 27.dp, tween(180), label = "Активный раздел")
        Box(
            Modifier.offset { androidx.compose.ui.unit.IntOffset(left.roundToPx(), 0) }
                .size(54.dp, 29.dp)
                .clip(RoundedCornerShape(15.dp))
                .background(Selected)
        )
        Row(Modifier.fillMaxWidth().selectableGroup()) {
            Section.entries.forEach { tab ->
                val selected = tab == current
                val tone by
                    animateColorAsState(if (selected) Mint else Soft, tween(150), label = tab.title)
                val interactions = remember { MutableInteractionSource() }
                val focused by interactions.collectIsFocusedAsState()
                Column(
                    Modifier.weight(widths[tab.ordinal])
                        .then(
                            if (focused) Modifier.border(1.dp, Mint, RoundedCornerShape(12.dp))
                            else Modifier
                        )
                        .selectable(
                            selected = selected,
                            interactionSource = interactions,
                            indication = null,
                            role = Role.Tab,
                            onClick = { select(tab) },
                        )
                        .heightIn(min = 51.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Box(Modifier.height(29.dp), contentAlignment = Alignment.Center) {
                        Symbol(tab.icon, tone, 20)
                    }
                    Spacer(Modifier.height(3.dp))
                    Text(
                        tab.title,
                        modifier = Modifier.semantics { contentDescription = tab.title },
                        color = tone,
                        textAlign = TextAlign.Center,
                        fontSize = if (compact) 10.sp else 11.sp,
                        lineHeight = 15.sp,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
            }
        }
    }
}

/** Предложить подтверждение переподключения только после правки активного плана. */
@Composable
internal fun PendingChanges(client: Client) {
    if (client.pending)
        Notice("Изменения ещё не действуют", Amber, "Переподключить") {
            client.connect(restart = true)
        }
}

/** Выбрать первичное действие по наличию сервера и состоянию VPN. */
@Composable
internal fun ConnectButton(client: Client, modifier: Modifier = Modifier) {
    val active = client.status.running
    val data = client.data
    val ready = data.needsTunnel
    val caption =
        when {
            active -> "Отключить"
            ready -> "Подключить"
            data.connections.isNotEmpty() -> "Настроить маршруты"
            else -> "Добавить"
        }
    Action(
        caption,
        modifier,
        when {
            active || ready -> R.drawable.ic_power
            data.connections.isNotEmpty() -> R.drawable.ic_router
            else -> R.drawable.ic_plus
        },
        primary = !active,
        enabled = !client.sheets.writing,
        tone = if (active) Color(0xFFB1F8E9) else Deep,
        fill = if (active) Color(0xFF184549) else Mint,
    ) {
        if (active) client.disconnect() else client.connect()
    }
}
