// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** Выпадающее меню и поиск на вымышленных измерениях без доступа к архиву устройства. */
@RunWith(AndroidJUnit4::class)
class TrafficDetailsTest {
    @get:Rule val compose = createComposeRule()

    /** Дождаться применения фильтра в фоновом потоке. */
    private fun awaitCount(count: Int) {
        compose.waitUntil(10_000) {
            compose
                .onAllNodesWithText("Найдено $count из 4", substring = true)
                .fetchSemanticsNodes()
                .isNotEmpty()
        }
    }

    /** Проверить выбор порядка, поиск за пределами тройки и возврат с тем же фильтром. */
    @Test
    fun searchAndSortWithinPeriod() {
        val data =
            TrafficBreakdown(
                listOf(
                    TrafficItem("a", "Альфа", Usage(35, 5), .4),
                    TrafficItem("b", "Бета", Usage(25, 5), .3),
                    TrafficItem("c", "Гамма", Usage(20, 0), .2),
                    TrafficItem("d", "Дельта", Usage(9, 1), .1),
                )
            )
        compose.setContent {
            RelativeTheme {
                val holder = rememberSaveableStateHolder()
                var open by remember { mutableStateOf(true) }
                if (open)
                    holder.SaveableStateProvider(1) {
                        TrafficDetails("Сервисы", "VPN · 7 дней", 100, data, Sky, false) {
                            open = false
                        }
                    }
                else Action("Весь список") { open = true }
            }
        }
        awaitCount(4)
        compose.onNodeWithContentDescription("Сортировка. Расход по убыванию").performClick()
        compose.onNodeWithText("Расход по убыванию").assertIsSelected()
        compose.onNodeWithText("Расход по возрастанию").performClick()
        compose.onNodeWithContentDescription("Поиск").performTextReplacement("дел")
        awaitCount(1)
        compose.onNodeWithText("10%").assertExists()
        compose.onNodeWithContentDescription("Закрыть список").performClick()
        compose.onNodeWithText("Весь список").performClick()
        awaitCount(1)
        compose.onNodeWithContentDescription("Сортировка. Расход по возрастанию").assertExists()
        compose.onNodeWithContentDescription("Поиск").performTextReplacement("несуществующий")
        awaitCount(0)
        compose.onNodeWithContentDescription("Очистить поиск").performClick()
        awaitCount(4)
    }
}
