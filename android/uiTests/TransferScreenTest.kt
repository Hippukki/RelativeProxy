// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.json.JSONArray
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** Пройти защищённые панели RP2 с вымышленными данными, без камеры, доступа к ПК и сохранения. */
@RunWith(AndroidJUnit4::class)
class TransferScreenTest {
    @get:Rule val compose = createAndroidComposeRule<Main>()
    private lateinit var client: Client

    /** Дождаться загрузки исходной ревизии для проверки отмены. */
    @Before
    fun loadClient() {
        compose.activityRule.scenario.onActivity { client = it.client }
        compose.waitUntil(30_000) { client.loaded }
        check(client.context.packageName == "app.relativeproxy.debug" && !Tunnel.state.running)
    }

    /** Открыть именно полученную редакцию настроек и проверить защиту первой формы. */
    private fun open(settings: ClientSettings) {
        val incoming =
            TransferBundle.read(
                obj(
                    "version" to 2,
                    "settings" to settings.json(),
                    "rules" to true,
                    "missing" to JSONArray(),
                )
                    .toString()
            )
        compose.runOnIdle { client.launch { client.reviewTransfer(incoming) } }
        compose.runOnIdle { check(client.sheets.sensitive && client.sheets.current?.fullScreen == true) }
    }

    /** Действовать в текущем диалоге независимо от положения кнопки при открытой клавиатуре. */
    private fun press(label: String) {
        compose
            .onNode(hasText(label) and hasClickAction() and hasAnyAncestor(isDialog()))
            .performSemanticsAction(SemanticsActions.OnClick)
    }

    /** Ссылка запрашивается отдельно, скрыта и не записывается даже после проверки состава. */
    @Test
    fun cancelSubscriptionAccess() {
        val original = client.data
        val sample = clientSample()
        val source = sample.subscriptions.single().copy(url = "https://demo.example/private-link")
        open(sample.copy(subscriptions = listOf(source)))
        press("Подключения · 3")
        compose.onNodeWithText("Подключения с ПК").assertExists()
        compose.onNodeWithText("fixture", substring = true).assertDoesNotExist()
        press("Готово")
        press("Ссылки не выбраны")
        press("Европа")
        press("Готово")
        press("Проверить")
        compose.waitUntil(25_000) { client.sheets.current?.title == "Сохранить импорт?" }
        compose.onNodeWithText("Выбрано · 1").assertExists()
        compose.onNodeWithText("private-link", substring = true).assertDoesNotExist()
        press("Отмена")
        compose.onNode(hasText("Европа") and hasAnyAncestor(isDialog())).assertExists()
        press("Отмена")
        compose.runOnIdle { check(client.data == original && client.sheets.current == null) }
    }

    /** При большом числе назначений поиск работает в отдельном списке, отмена возвращает форму. */
    @Test
    fun searchWindowsMappings() {
        val original = client.data
        val sample = clientSample()
        val windows =
            sample.groups.last().copy(items = List(6) { RouteMember("windows", "demo-$it.exe") })
        open(sample.copy(groups = sample.groups.dropLast(1) + windows))
        press("Заменить правила телефона правилами компьютера")
        press("Сопоставить приложения")
        compose.onNodeWithContentDescription("Поиск").performTextReplacement("demo-5")
        compose.onNodeWithText("demo-5.exe").assertExists()
        compose.onNodeWithText("demo-0.exe").assertDoesNotExist()
        press("Отмена")
        compose.onNodeWithText("Импорт с ПК · RP2").assertExists()
        press("Отмена")
        compose.runOnIdle { check(client.data == original && client.sheets.current == null) }
    }
}
