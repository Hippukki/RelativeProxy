// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.unit.dp
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** Примеры состояний маршрутов без запуска VPN и изменений в хранилище. */
@RunWith(AndroidJUnit4::class)
class RoutesScreenTest {
    @get:Rule val compose = createComposeRule()

    /** Заголовок поясняет короткую команду, после создания наборов она остаётся под списком. */
    @Test
    fun poolListAndCreation() {
        val settings = mutableStateOf(ClientSettings())
        val first = ServerPool("Европа", listOf("demo-de"))
        val second = ServerPool("Видео", listOf("demo-fi"))
        val opened = mutableListOf<ServerPool?>()
        compose.setContent {
            RelativeTheme {
                val data = settings.value
                LazyColumn { serverPoolRows(data) { opened.add(it) } }
            }
        }
        val add = compose.onNodeWithContentDescription("Добавить группу серверов")
        compose.onNodeWithText("Группы серверов").assertIsDisplayed()
        add.assertTextEquals("Добавить группу").assertIsDisplayed().performClick()
        compose.runOnIdle {
            check(opened == listOf(null))
            settings.value = ClientSettings(pools = listOf(first, second))
        }
        compose.onNodeWithText("Группы серверов").assertIsDisplayed()
        val last = compose.onNodeWithText(second.name)
        check(last.fetchSemanticsNode().boundsInRoot.bottom <= add.fetchSemanticsNode().boundsInRoot.top)
        last.performClick()
        compose.onNodeWithText(first.name).performClick()
        add.performClick()
        compose.runOnIdle { check(opened == listOf(null, second, first, null)) }
    }

    /** Смешанный состав на узком экране занимает одну строку, типы различимы без цвета. */
    @Test
    fun mixedConditionsOnNarrowScreen() {
        val parts =
            mapOf(
                ConditionKind.Services to listOf("Длинное название сервиса", "Видео"),
                ConditionKind.Domains to listOf("example.org"),
                ConditionKind.Apps to listOf("Браузер"),
            )
        compose.setContent {
            RelativeTheme { Column(Modifier.width(172.dp)) { ConditionStrip(parts) } }
        }
        val heights =
            listOf("Сервисы", "Домены", "Приложения").map { label ->
                compose.onNodeWithContentDescription(label).assertIsDisplayed()
                    .fetchSemanticsNode().boundsInRoot.top
            }
        check(heights.distinct().size == 1)
        compose.onNodeWithText("2").assertIsDisplayed()
        compose.onAllNodesWithText("1").assertCountEquals(2)
    }

    /** Условия другой платформы не теряются и не считаются установленными приложениями Android. */
    @Test
    fun legacyExceptionsAndExactDomains() {
        val catalog = ServiceCatalog.read(null)
        val exception =
            RouteGroup(
                "Банк",
                listOf(
                    RouteMember("android", "example.bank"),
                    RouteMember("windows", "bank.exe"),
                ),
                alwaysDirect = true,
            )
        val sections = exception.sections(catalog, mapOf("example.bank" to "Банк"))
        check(sections[ConditionKind.Apps] == listOf("Банк"))
        check(sections[ConditionKind.Windows] == listOf("bank.exe"))
        val group =
            RouteGroup(
                "Сайты",
                listOf(RouteMember("domain", "example.org"), RouteMember("full", "www.example.org")),
            )
        check(
            group.sections(catalog, emptyMap())[ConditionKind.Domains] ==
                listOf("example.org", "full:www.example.org")
        )
    }
}

/** Оба плюса проверяются на настоящем экране, без сохранения созданных черновиков. */
@RunWith(AndroidJUnit4::class)
class RouteCreationTest {
    @get:Rule val compose = createAndroidComposeRule<Main>()

    @Test
    fun openServiceGroupAndServerPoolSeparately() {
        lateinit var client: Client
        compose.activityRule.scenario.onActivity { client = it.client }
        compose.waitUntil(30_000) { client.loaded && client.savedPlan != null }
        val before = client.data
        compose.onNodeWithContentDescription("Маршруты").performClick()
        compose.onNodeWithContentDescription("Добавить группу сервисов").performClick()
        compose.waitUntil(20_000) { client.sheets.current?.title == "Новая группа" }
        compose.onNodeWithContentDescription("Название группы").assertIsDisplayed()
        compose.onNodeWithText("Отмена").performClick()

        val addPool = hasContentDescription("Добавить группу серверов") and hasClickAction()
        compose.onNode(hasScrollToIndexAction()).performScrollToNode(addPool)
        compose.onNode(addPool).performClick()
        compose.onNodeWithContentDescription("Название группы серверов").assertIsDisplayed()
        compose.onNodeWithText("Отмена").performClick()
        compose.runOnIdle { check(client.data == before && client.sheets.current == null) }
    }
}
