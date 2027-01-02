// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** Синтетические замеры и черновики без запросов к провайдерам и записи в хранилище. */
@RunWith(AndroidJUnit4::class)
class ConnectionsScreenTest {
    @get:Rule val compose = createAndroidComposeRule<Main>()

    /** При вводе видны фильтры. После выхода команды работают с той же выборкой. */
    @Test
    fun compactSearchPreservesFilters() {
        lateinit var client: Client
        compose.activityRule.scenario.onActivity { client = it.client }
        compose.waitUntil(30_000) { client.loaded }
        compose.runOnIdle { client.go(Section.Profiles) }
        val add = compose.onNodeWithContentDescription("Добавить подключение")
        val search = compose.onNode(hasSetTextAction())
        val back = compose.onNodeWithContentDescription("Вернуться к подключениям")
        val actions = listOf("Подписки", "Сравнить", "QR с ПК")
        add.assertIsDisplayed()
        search.performClick()
        back.assertIsDisplayed()
        add.assertDoesNotExist()
        actions.forEach { compose.onNodeWithText(it).assertDoesNotExist() }
        search.performTextReplacement("Германия")
        compose.onNodeWithContentDescription("Только избранные")
            .performSemanticsAction(SemanticsActions.OnClick)
        search.performImeAction()
        search.assertIsNotFocused().assertTextContains("Германия")
        compose.onNodeWithContentDescription("Показать все подключения").assertIsDisplayed()
        actions.forEach { compose.onNodeWithText(it).assertExists() }
        add.assertIsDisplayed()

        search.performClick()
        compose.onNodeWithContentDescription("Очистить поиск")
            .performSemanticsAction(SemanticsActions.OnClick)
        search.assertIsFocused()
        back.performSemanticsAction(SemanticsActions.OnClick)
        search.assertIsNotFocused()
        add.assertIsDisplayed()

        search.performClick()
        back.assertExists()
        compose.activityRule.scenario.onActivity { it.onBackPressedDispatcher.onBackPressed() }
        back.assertDoesNotExist()
        add.assertIsDisplayed()
        compose.runOnIdle { check(client.page == Section.Profiles) }
    }

    /** Сортировка по команде учитывает числовую задержку и оставляет пропуски внизу. */
    @Test
    fun compareSnapshot() {
        val settings = clientSample()
        val source = settings.connections.filter { it.source == "demo" }
        val checks = mutableMapOf("demo-de" to 125, "demo-fi" to 32)
        val snapshot = checks.toMap()
        checks["demo-de"] = 9
        check(source.profileOrder(null).first().id == "demo-de")
        check(source.profileOrder(snapshot).first().id == "demo-fi")
        check(source.profileOrder(checks).first().id == "demo-de")
        check(source.profileOrder(mapOf("demo-fi" to 90)).last().id == "demo-de")
        val labels = settings.searchLabels().getValue("demo-de")
        check("европа" in labels && "германия" in labels)
        check("fixture" !in labels && "de.example" !in labels)
    }

    /** Проверять обе части закрепления, в том числе когда в той же стране остался другой узел. */
    @Test
    fun requirePinnedServerWithinCountry() {
        val settings = clientSample()
        val servers = settings.eligible()
        check(servers.supportsExit("demo-de", "DE"))
        check(!servers.supportsExit("demo-de", "FI"))
        check(!servers.filterNot { it.id == "demo-de" }.supportsExit(null, "DE"))
        val alternative = servers.first().copy(id = "other-de")
        check(!listOf(alternative).supportsExit("demo-de", "DE"))
        check(listOf(alternative).supportsExit(null, "DE"))
    }

    /** Обращаться к кнопкам текущей панели, даже если на основном экране есть тёзки. */
    private fun press(label: String) {
        compose
            .onNode(hasText(label) and hasClickAction() and hasAnyAncestor(isDialog()))
            .performSemanticsAction(SemanticsActions.OnClick)
    }

    /** Поиск не теряет скрытые отметки, снятие страны требует замены, отмена сохраняет исходник. */
    @Test
    fun filteredPoolDraft() {
        lateinit var client: Client
        compose.activityRule.scenario.onActivity { client = it.client }
        compose.waitUntil(30_000) { client.loaded }
        val original = client.data
        val sample = clientSample()
        val pool = sample.pools.single()
        compose.runOnIdle { client.launch { client.editPool(sample, pool) } }
        press("Франкфурт, Хельсинки")
        compose.onNodeWithText("Выбрано 2 из 3").assertExists()
        press("Выбрано · 2")
        compose.onNode(hasText("Рабочий") and hasAnyAncestor(isDialog())).assertDoesNotExist()
        val search = compose.onNodeWithContentDescription("Сервер, страна или источник")
        search.performTextReplacement("Германия")
        compose.waitUntil(15_000) {
            compose.onAllNodesWithText("Выбрано · 1").fetchSemanticsNodes().isNotEmpty()
        }
        press("Франкфурт")
        compose.onNodeWithText("Выбрано 1 из 3").assertExists()
        compose.onNodeWithText("В группе потребуется выбрать новый выход.").assertExists()
        press("Готово")
        compose.onNodeWithText("Нужно выбрать заново").assertExists()
        press("Готово")
        compose.onNodeWithText("Добавьте сервер из выбранной страны или смените выход.").assertExists()
        press("Отмена")
        compose.runOnIdle { check(client.data == original && client.sheets.current == null) }
    }
}
