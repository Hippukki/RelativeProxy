// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.os.Build
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import org.junit.Assume.assumeTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/**
 * Явный прогон на пустом эмуляторе. Системное разрешение выдаёт пользователь. Во время проверки
 * перехватывается трафик эмулятора, разрешённых выходов нет.
 */
@RunWith(AndroidJUnit4::class)
class VpnLifecycleTest {
    @get:Rule val compose = createAndroidComposeRule<Main>()

    /**
     * Подтвердить запуск, отменить и повторить переподключение, проверить закрытие настоящего TUN.
     */
    @Test
    fun restart() {
        assumeTrue(InstrumentationRegistry.getArguments().getString("realVpn") == "true")
        check(Build.HARDWARE in setOf("ranchu", "goldfish"))
        lateinit var client: Client
        compose.activityRule.scenario.onActivity { client = it.client }
        compose.waitUntil(20_000) { client.loaded }
        val original = client.data
        check(
            !Tunnel.state.running &&
                !client.unavailable &&
                client.context.packageName == "app.relativeproxy.debug"
        )
        check(original.connections.all { it.id in setOf("demo-de", "demo-fi", "demo-work") })
        val sample = clientSample()
        val local =
            ClientSettings(
                revision = original.revision,
                activeId = sample.activeId,
                connections = sample.manual,
                rest = RouteGroup.rest(true).copy(paused = true),
            )
        check(SessionPlan(local).routes.all { it.servers.isEmpty() && !it.allowDirect })
        try {
            runBlocking(Dispatchers.Main) { client.save(local) }
            val first = client.data.revision
            val start = hasText("Подключить") and hasClickAction()
            compose.waitUntil(10_000) {
                compose.onAllNodes(start).fetchSemanticsNodes().isNotEmpty()
            }
            compose.onNode(start).performClick()
            confirm("Подключить")
            compose.waitUntil(120_000) { ready(first) }
            val previous = checkNotNull(Tunnel.tracker)
            val limit = TrafficLimit("demo-work", 1_000_000_000L)
            runBlocking(Dispatchers.Main) {
                client.save(client.data.copy(limits = listOf(limit)), deferred = true)
            }
            val second = client.data.revision
            check(second != first && client.pending)
            compose.onNodeWithText("Переподключить").performClick()
            confirm("Отмена")
            check(ready(first) && previous === Tunnel.tracker && client.pending)
            compose.onNodeWithText("Переподключить").performClick()
            confirm("Переподключить")
            compose.waitUntil(30_000) { ready(second) && !client.pending }
            check(previous !== Tunnel.tracker && client.applied.limits.single() == limit)
            compose.onNodeWithText("Отключить").performClick()
            confirm("Отключить")
            compose.waitUntil(30_000) { !Tunnel.state.running }
            check(Tunnel.tracker == null && Tunnel.snapshot == null && Tunnel.meter == null)
        } finally {
            if (Tunnel.state.running) Tunnel.stop(client.context)
            compose.waitUntil(30_000) { !Tunnel.state.running }
            runBlocking(Dispatchers.Main) {
                client.save(original.copy(revision = client.data.revision))
            }
        }
    }

    /** Проверять готовность по данным ядра, а не по тексту уведомления. */
    private fun ready(revision: String): Boolean =
        Tunnel.state.running &&
            Tunnel.snapshot?.revision == revision &&
            Tunnel.meter != null &&
            Tunnel.state.revision == revision &&
            Tunnel.state.selections[ExitRoute.DEFAULT] == ExitRoute.BLOCK

    /** Нажать именно кнопку в панели, даже если на обзоре есть одноимённая команда. */
    private fun confirm(label: String) {
        val button = hasAnyAncestor(isDialog()) and hasText(label) and hasClickAction()
        compose.waitUntil(15_000) { compose.onAllNodes(button).fetchSemanticsNodes().isNotEmpty() }
        compose.onNode(button).performClick()
    }
}
