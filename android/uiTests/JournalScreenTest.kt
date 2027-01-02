// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.view.WindowManager
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class JournalScreenTest {
    @get:Rule val compose = createAndroidComposeRule<JournalActivity>()

    /** Сводка остаётся над фильтром. В названии уровня и вариантах выбора нет счётчиков. */
    @Test
    fun eventCountFollowsLevel() {
        compose.activityRule.scenario.onActivity { check(it.packageName == "app.relativeproxy.debug") }
        journal.warning("PermissionDenied")
        compose.activityRule.scenario.recreate()
        compose.activityRule.scenario.onActivity {
            check(it.window.attributes.flags and WindowManager.LayoutParams.FLAG_SECURE != 0)
        }
        val records = journal.entries()
        val warnings = records.count { it.level == Severity.WARNING }
        val total = records.size.toString()
        val filtered = "$warnings из $total"

        fun bounds(text: String) =
            compose.onNodeWithText(text).assertIsDisplayed().fetchSemanticsNode().boundsInRoot

        val events = bounds("События")
        check(bounds("Журнал подключений").bottom <= events.top)
        check(bounds(total).left >= events.right)
        check(events.bottom <= bounds("Все").top)

        fun option(text: String) =
            compose.onNode(hasText(text) and hasClickAction() and hasAnyAncestor(isDialog()))

        compose.onNodeWithText("Все").performClick()
        for (label in listOf("Все", "Инфо", "Внимание", "Ошибки"))
            option(label).assertExists()
        option("Внимание").performClick()
        compose.onNodeWithText("Внимание").assertIsDisplayed()
        compose.onNodeWithText(filtered).assertIsDisplayed()
        compose.onAllNodesWithText("Нет разрешения на VPN").onFirst().assertIsDisplayed()

        compose.activityRule.scenario.recreate()
        compose.onNodeWithText(filtered).assertIsDisplayed()
        compose.onNodeWithText("Внимание").performClick()
        option("Все").performClick()
        compose.onNodeWithText(total).assertIsDisplayed()
        compose.onNodeWithText(filtered).assertDoesNotExist()
    }
}
