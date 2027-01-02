// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.graphics.Bitmap
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import java.io.File
import java.time.LocalDate
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import org.json.JSONObject
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** Настоящие Main и Keystore в отдельном пакете debug. Сетевые адреса и замеры вымышлены. */
@RunWith(AndroidJUnit4::class)
class ClientScreenTest {
    @get:Rule val compose = createAndroidComposeRule<Main>()
    private lateinit var client: Client

    /** Загрузить вымышленные профили в отдельный пакет, не заменяя незнакомые записи. */
    @Before
    fun loadSample() {
        compose.activityRule.scenario.onActivity { client = it.client }
        compose.waitUntil(30_000) { client.loaded }
        check(client.context.packageName == "app.relativeproxy.debug" && !client.unavailable)
        check(
            !Tunnel.state.running &&
                client.data.connections.all { it.id in setOf("demo-de", "demo-fi", "demo-work") }
        )
        val sample = clientSample()
        val group =
            sample.groups
                .last()
                .copy(items = listOf(RouteMember("domain", "bank.example")), alwaysDirect = false)
        val next =
            sample.copy(
                revision = client.data.revision,
                groups = sample.groups.dropLast(1) + group,
                pools = listOf(sample.pools.single().copy(country = null)),
            )
        runBlocking(Dispatchers.Main) { client.save(next) }
        compose.waitForIdle()
    }

    /** Пересоздание окна не теряет введённое имя. Отмена не записывает черновик. */
    @Test
    fun keepDraftAndCancel() {
        val before = client.data
        click("Подключения")
        compose.onNodeWithContentDescription("Добавить подключение").performClick()
        compose.runOnIdle { check(client.sheets.current?.compact == true) }
        click("Прокси вручную")
        compose.runOnIdle { check(client.sheets.current?.fullScreen == true) }
        compose.onNodeWithContentDescription("Название").performTextInput("Черновик")
        compose.activityRule.scenario.recreate()
        compose.activityRule.scenario.onActivity { check(it.client === client) }
        compose.onNodeWithText("Черновик").assertIsDisplayed()
        // После пересоздания окна клавиатура и сообщение об ошибке могут сдвинуть обе кнопки.
        // Проверяем доступность кнопки и вызываем её действие без привязки к координатам.
        fun editorAction(label: String) {
            compose
                .onNode(hasText(label) and hasClickAction() and hasAnyAncestor(isDialog()))
                .assertIsDisplayed()
                .assertIsEnabled()
                .performSemanticsAction(SemanticsActions.OnClick)
        }

        editorAction("Сохранить")
        compose.onNodeWithText("Заполните все поля.", substring = true).assertIsDisplayed()
        compose.onNodeWithText("Черновик").assertExists()
        editorAction("Отмена")
        compose.runOnIdle { check(client.sheets.current == null) }
        compose.onNodeWithText("Новый профиль").assertDoesNotExist()
        compose.onNodeWithText("Черновик").assertDoesNotExist()
        check(client.data == before && Vault.load(client.context) == before)
    }

    /** Внутри закреплённой страны после перезагрузки видны все варианты, включая автовыбор. */
    @Test
    fun returnToCountryPool() {
        val initial = client.data
        val pool = initial.pools.single().copy(country = "DE")
        val servers =
            initial.connections.map {
                if (it.id == "demo-fi") it.copy(name = "Берлин", country = "DE") else it
            }
        runBlocking(Dispatchers.Main) {
            client.save(initial.copy(pools = listOf(pool), connections = servers))
        }
        for (choice in listOf("Берлин", "Автовыбор")) {
            compose.runOnIdle { client.launch { client.quickServer("demo-video") } }
            awaitText("Выбор сервера")
            compose.onNodeWithText("Франкфурт").assertExists()
            compose
                .onNode(hasText(choice) and hasClickAction() and hasAnyAncestor(isDialog()))
                .performScrollTo()
                .performClick()
            click("Применить")
            awaitText("Перед применением")
            click("Применить")
            waitForCommit()
            val saved = Vault.load(client.context)
            check(saved.pools.single().country == "DE")
            val expected = if (choice == "Берлин") listOf("demo-fi") else pool.members
            check(SessionPlan(saved).routes.single { it.id == "demo-video" }.servers == expected)
            val reloaded = compose.runOnIdle { client.reload() }
            runBlocking { reloaded.join() }
            check(client.data == saved)
        }
    }

    /** При отмене подтверждения возвращается тот же экран с выбранным сервером. */
    @Test
    fun chooseOneGroupAndCheckPending() {
        val before = client.data
        simulateConnected()
        awaitText("Видео")
        click("Видео")
        compose.onNodeWithText("203.0.113.42").assertExists()
        awaitText("Сегодня")
        click("Сменить сервер")
        compose.onNodeWithText("Хельсинки").performScrollTo().performClick()
        click("Применить")
        awaitText("Перед применением")
        click("Отмена")
        compose.onNodeWithText("Выбор сервера").assertExists()
        click("Применить")
        awaitText("Перед применением")
        click("Сохранить на следующий запуск")
        waitForCommit()
        val next = Vault.load(client.context)
        check(next.groups.drop(1) == before.groups.drop(1) && next.pools.single().pin == "demo-fi")
        check(client.pending && client.applied == before)
        click("Переподключить")
        awaitText("Переподключить VPN?")
        click("Отмена")
        check(client.pending && client.applied == before && !Tunnel.state.running)
    }

    /** Навигация, вложенность, фильтр, сверка выхода и дневной график используют одни данные. */
    @Test
    fun overviewProfilesRoutesAndStatistics() {
        seedHistory()
        simulateConnected()
        awaitText("Потрачено ", partial = true)
        val globe = hasContentDescription("Карта маршрутов. Проверено выходов · 2")
        compose.waitUntil(20_000) { compose.onAllNodes(globe).fetchSemanticsNodes().isNotEmpty() }
        compose.onNode(globe).assertIsDisplayed()
        snapshot("overview")
        compose.onNodeWithContentDescription("Настройки и действия").performClick()
        compose.onNodeWithText("Блокировка при обрыве").performScrollTo().performClick()
        awaitText("Открыть настройки")
        compose.onNodeWithContentDescription("Назад").performClick()
        compose.onNodeWithText("Настройки и действия").assertExists()
        click("Готово")

        click("Подключения")
        snapshot("profiles")
        compose.onNodeWithContentDescription("Только избранные").performClick()
        compose.onNodeWithText("Хельсинки").assertDoesNotExist()
        click("Франкфурт")
        compose.onNodeWithText("203.0.113.42").assertExists()
        compose.onNodeWithText("Проверено").assertExists()
        click("Отмена")
        click("Обзор")
        click("Подключения")
        compose.onNodeWithText("Хельсинки").assertDoesNotExist()
        compose.onNodeWithContentDescription("Показать все подключения").performClick()
        compose.onNode(hasScrollToIndexAction()).performScrollToNode(hasText("Хельсинки"))
        compose.onNodeWithText("Хельсинки").assertIsDisplayed()

        click("Маршруты")
        snapshot("routes")
        compose.onNodeWithContentDescription("Проверить маршрут").performClick()
        awaitText("Укажите домен или приложение.")
        val input = compose.onNodeWithContentDescription("Сайт или адрес доставки")
        input.performTextInput("www.youtube.com")
        compose.onNodeWithText("СЕЙЧАС  /  Видео").assertExists()
        input.performTextReplacement("bank.example")
        compose.onNodeWithText("СЕЙЧАС  /  Банк").assertExists()
        click("Готово")

        click("Трафик")
        click("7 дней")
        val chart = hasContentDescription("Расход по дням", substring = true)
        compose.waitUntil(20_000) { compose.onAllNodes(chart).fetchSemanticsNodes().isNotEmpty() }
        snapshot("traffic")
        compose.onNode(chart).performScrollTo().performTouchInput { click(center) }
        compose.onNodeWithText("За день").assertExists()
        compose.onNode(chart).performScrollTo().performTouchInput { click(center) }
        compose.onNodeWithText("За период").assertExists()
        click("VPN")
        compose.onNode(chart).performScrollTo().performTouchInput { click(center) }
        compose.onNodeWithText("За день").assertExists()
        compose.onNode(hasScrollToIndexAction()).performScrollToIndex(0)
        click("Сегодня")
        compose.onNode(chart).assertDoesNotExist()
        // Обе вкладки уже рассчитаны. Возврат к неделе должен снять выбор старого дня.
        click("7 дней")
        compose.onNode(chart).assertExists()
        compose.onNodeWithText("За период").assertExists()
        compose.onNode(hasScrollToIndexAction())
            .performScrollToNode(hasText("Данные поставщика", substring = true))
        click("Обзор")
        awaitText("Потрачено ", partial = true)
        compose.onNode(hasText("Потрачено ", substring = true) and hasClickAction())
            .performScrollTo().performClick()
        awaitText("Рабочий · HTTPS")
        compose.onNodeWithText("Сегодня").assertIsDisplayed()
        check(client.trafficRange == 2 && client.trafficProfile == "demo-work")
    }

    /**
     * Отмена итоговой сверки не изменяет телефон. Повторное подтверждение применяет весь RP2 один
     * раз.
     */
    @Test
    fun transferReviewAndMapping() {
        val original = client.data
        val exclusion = "org.example.clock"
        val local = ClientSettings(revision = original.revision, excludedApps = listOf(exclusion))
        runBlocking(Dispatchers.Main) { client.save(local) }
        val empty = client.data
        try {
            val transfer = sampleTransfer()
            compose.waitUntil(20_000) { client.installed.isNotEmpty() }
            val (app, label) = client.applications().first()
            compose.runOnIdle { client.launch { client.reviewTransfer(transfer) } }
            awaitText("Импорт с ПК · RP2")
            compose.onNodeWithText("Добавить новые лимиты · 1").performScrollTo().performClick()
            compose
                .onNodeWithText("Заменить правила телефона правилами компьютера")
                .performScrollTo()
                .performClick()
            val choice = compose.onNodeWithText("Оставить исходную запись")
            choice.performScrollTo().assertIsDisplayed().performClick()
            compose.waitForIdle()
            check(client.sheets.current?.title == "bank.exe") {
                "Expected mapping picker, got " + client.sheets.current?.title
            }
            val selected = hasText(app, substring = true) and hasClickAction()
            compose.onNode(selected).performScrollTo().assertIsDisplayed().performClick()
            click("Проверить")
            awaitText("Сохранить импорт?")
            click("Отмена")
            check(Vault.load(client.context) == empty)
            compose.onNodeWithText(label).assertExists()
            click("Проверить")
            awaitText("Сохранить импорт?")
            click("Сохранить")
            waitForCommit()
            val imported = Vault.load(client.context)
            check(imported.connections.size == 3 && imported.limits.size == 1)
            check(
                imported.groups.single { it.alwaysDirect }.items ==
                    listOf(RouteMember("android", app))
            )
            check(imported.excludedApps == listOf(exclusion))
        } finally {
            restore(original)
        }
    }

    /** Пересчёт пакета требует отдельного согласия и не меняет лимит работающего сеанса. */
    @Test
    fun confirmQuota() {
        val original = client.data
        simulateConnected()
        click("Трафик")
        val title = "Рабочий · Лимит 10 ГБ"
        compose.onNode(hasScrollToIndexAction()).performScrollToNode(hasText(title))
        click(title)
        awaitText("Лимит · Рабочий")
        val input = compose.onNodeWithContentDescription("Размер пакета в ГБ")
        input.performTextReplacement("2,4")
        click("Проверить")
        awaitText("Применить лимит?")
        click("Отмена")
        check(client.data == original)
        compose.onNodeWithText("2,4").assertExists()
        click("Проверить")
        awaitText("Применить лимит?")
        click("Сохранить")
        waitForCommit()
        check(client.pending && client.applied == original)
        check(Vault.load(client.context).limits.single().bytes == 2_400_000_000L)
    }

    /** Избранное не меняет трафик. Новое назначение применяется после переподключения. */
    @Test
    fun favoriteAndDeferredAssignment() {
        simulateConnected()
        val active = client.applied
        click("Подключения")
        compose.onNode(hasScrollToIndexAction()).performScrollToNode(hasText("Франкфурт"))
        compose.onNodeWithContentDescription("Убрать из избранного · Франкфурт").performClick()
        compose.waitUntil(20_000) { !client.data.connections.first().favorite }
        check(!client.pending && client.applied === active)
        click("Франкфурт")
        click("Назначить группе")
        click("Остальной трафик")
        awaitText("Проверить изменения")
        click("Проверить изменения")
        awaitText("Перед применением")
        click("Сохранить на следующий запуск")
        waitForCommit()
        val saved = Vault.load(client.context)
        check(client.pending && client.applied === active && !saved.single)
        check(saved.activeId == null && saved.rest.ref == "demo-de" && saved.groups == active.groups)
        runBlocking(Dispatchers.Main) {
            client.save(active.copy(revision = client.data.revision), deferred = true)
        }
        check(!client.pending)
    }

    /** Поиск должен находить последнюю запись, не создавая все строки длинной подписки. */
    @Test
    fun largeSubscription() {
        val original = client.data
        val sample = original.connections.first()
        val maximum = ClientSettings.MAX_CONNECTIONS
        val extra =
            (original.connections.size + 1..maximum).map { index ->
                sample.copy(id = "test-$index", name = "Сервер $index", favorite = false)
            }
        try {
            runBlocking(Dispatchers.Main) {
                client.save(original.copy(connections = original.connections + extra))
            }
            val started = android.os.SystemClock.elapsedRealtime()
            click("Подключения")
            compose.onNode(hasScrollToIndexAction()).performScrollToNode(hasText("Сервер 4"))
            val rows =
                compose.onAllNodesWithText("Сервер ", substring = true).fetchSemanticsNodes().size
            check(rows in 1..49)
            val screen = android.os.SystemClock.elapsedRealtime()
            val labels = client.data.searchLabels()
            val term = "Сервер $maximum"
            val normalized = term.lowercase()
            val indexTime = android.os.SystemClock.elapsedRealtime() - screen
            val filterStart = android.os.SystemClock.elapsedRealtime()
            val found = client.data.connections.filter { normalized in labels.getValue(it.id) }
            val searchTime = android.os.SystemClock.elapsedRealtime() - filterStart
            check(found.single().name == term)
            val typing = android.os.SystemClock.elapsedRealtime()
            val field = compose.onNode(hasSetTextAction())
            field.performTextInput("Сервер $maximum")
            val result = hasText("Сервер $maximum") and !hasSetTextAction()
            compose.waitUntil(20_000) {
                compose.onAllNodes(result).fetchSemanticsNodes().isNotEmpty()
            }
            compose.onNode(result).performScrollTo().assertIsDisplayed()
            compose.onNodeWithText("Сервер 4").assertDoesNotExist()
            val filtering = android.os.SystemClock.elapsedRealtime() - typing
            android.util.Log.i(
                "RPCheck",
                "$maximum profiles, $rows visible, list ${screen - started} ms, index $indexTime ms, search $searchTime ms, input + layout $filtering ms",
            )
        } finally {
            restore(original)
        }
    }

    /** Поиск и отмена вложенного выбора не меняют исходное назначение или состав группы. */
    @Test
    fun cancelGroupComposition() {
        val original = client.data
        click("Маршруты")
        click("Видео")
        awaitText("Изменить группу")
        click("Сервисы, домены и приложения")
        awaitText("Состав группы")
        val search = compose.onNodeWithContentDescription("Поиск сервиса")
        search.performTextInput("youtube")
        compose.waitUntil(10_000) {
            compose.onAllNodes(hasContentDescription("Состав · ", substring = true))
                .fetchSemanticsNodes().isNotEmpty()
        }
        compose.onAllNodes(hasContentDescription("Состав · ", substring = true))
            .onFirst().performSemanticsAction(SemanticsActions.OnClick)
        awaitText("Состав набора")
        click("Понятно")
        awaitText("Состав группы")
        search.assertTextContains("youtube")
        click("Отмена")
        awaitText("Изменить группу")
        click("Один сервер")
        awaitText("Подключение")
        // Выбираем режим редактора, а не одноимённые строки маршрутов под редактором.
        val directMode =
            compose.onNode(
                hasText("Напрямую") and hasClickAction() and
                    SemanticsMatcher.expectValue(SemanticsProperties.Role, Role.RadioButton) and
                    hasAnyAncestor(isDialog())
            )
        if (!directMode.isDisplayed()) directMode.performScrollTo()
        directMode.performClick()
        directMode.assertIsSelected()
        compose.onNodeWithText("Если сервер недоступен").assertDoesNotExist()
        click("Отмена")
        waitForCommit()
        check(client.data == original)
    }

    /** Проверить смену страны сразу для YouTube и Twitch, сохранив рабочий прокси. */
    @Test
    fun choosePoolCountry() {
        val original = client.data
        val initial = original.copy(pools = listOf(original.pools.single().copy(country = "DE")))
        runBlocking(Dispatchers.Main) { client.save(initial) }
        click("Маршруты")
        awaitText("Только Германия")
        snapshot("germany")
        click("Видео")
        awaitText("Изменить группу")
        compose.onNodeWithText("Оформление группы").performScrollTo().performClick()
        awaitText("Сбросить")
        compose.onNodeWithContentDescription("Мятный").performScrollTo().performClick()
        compose.onNodeWithContentDescription("Ракета").performScrollTo().performClick()
        click("Готово")
        awaitText("Ракета · Мятный")
        check(client.data.groups.single { it.id == "demo-video" }.groupIcon == null)
        compose.onNodeWithText("Изменить группу серверов").performScrollTo().performClick()
        val country = hasText("Только Германия") and hasAnyAncestor(isDialog())
        compose.onNode(country).performScrollTo().performClick()
        compose.onNodeWithText("Только Финляндия").performScrollTo().performClick()
        click("Готово")
        click("Проверить изменения")
        awaitText("Перед применением")
        click("Применить")
        waitForCommit()
        awaitText("Только Финляндия")
        snapshot("finland")
        val plan = SessionPlan(Vault.load(client.context))
        val video = plan.settings.groups.single { it.id == "demo-video" }
        check(video.groupIcon == "rocket" && video.groupColor == "mint")
        check(plan.routes.first { it.id == "demo-video" }.servers == listOf("demo-fi"))
        check(plan.routes.first { it.id == "demo-office" }.servers == listOf("demo-work"))
        check(
            plan.index.match(null, "youtube.com").group.id ==
                plan.index.match(null, "twitch.tv").group.id
        )
    }

    /**
     * Локальные выпуски A и B сравниваются до подтверждения. Адреса и каталог при отмене не
     * меняются.
     */
    @Test
    fun reviewCatalog() {
        val original = client.data
        val tests = InstrumentationRegistry.getInstrumentation().context.assets
        val metadata =
            client.context.assets.open("metadata.json").bufferedReader().use {
                JSONObject(it.readText())
            }
        fun catalog(tag: String, asset: String): CatalogDirectory {
            val bytes = tests.open(asset).use { it.readBytes() }
            return CatalogDirectory(V2FlyRelease(tag, bytes, V2FlyRelease.digest(bytes)), metadata)
        }
        val first = catalog("20990101000000", "v2fly-a.yml")
        val second = catalog("20990102000000", "v2fly-b.yml")
        val (video, work) = original.groups
        val next =
            original.copy(
                catalog = null,
                groups =
                    listOf(
                        video.copy(
                            items =
                                listOf(
                                    RouteMember("service", "youtube"),
                                    RouteMember("service", "partial-video"),
                                )
                        ),
                        work.copy(items = listOf(RouteMember("android", "com.android.chrome"))),
                    ),
            )
        try {
            runBlocking(Dispatchers.Main) { client.save(next.copy(catalog = first.pin(next))) }
            val saved = client.data
            click("Маршруты")
            click("Каталог")
            awaitText("Каталог сервисов")
            snapshot("catalog", panel = true)
            click("Закрыть")
            compose.runOnIdle { client.launch { client.compareRelease(second) } }
            awaitText("Сравнить также частичные наборы")
            click("Сравнить также частичные наборы")
            snapshot("catalog-partial", panel = true)
            click("Сравнить")
            awaitText("Перед применением")
            snapshot("catalog-review", panel = true)
            click("Все изменения")
            awaitText("new.stream-delivery.test", partial = true)
            snapshot("catalog-addresses", panel = true)
            click("Понятно")
            click("Отмена")
            click("Отмена")
            check(Vault.load(client.context) == saved)
        } finally {
            restore(original)
        }
    }

    /** Проверка одного сайта раздельно отражает решение сеанса и сохранённое изменение. */
    @Test
    fun currentAndSavedRoute() {
        val original = client.data
        simulateConnected()
        val work = original.groups.first { it.id == "demo-office" }
        val direct = work.copy(target = "direct", ref = null)
        val next =
            original.copy(groups = original.groups.map { if (it.id == work.id) direct else it })
        runBlocking(Dispatchers.Main) { client.save(next, deferred = true) }
        compose.runOnIdle { client.launch { client.inspect(work) } }
        awaitText("СЕЙЧАС  /  Работа")
        awaitText("ПОСЛЕ ПЕРЕПОДКЛЮЧЕНИЯ  /  Работа")
        compose.waitUntil(10_000) {
            compose.onAllNodesWithText("Ждём подтверждения выхода.").fetchSemanticsNodes().isEmpty()
        }
        snapshot("route-check", panel = true)
        click("Готово")
        check(client.pending && client.applied == original)
        click("Маршруты")
        awaitText("Сейчас · Рабочий")
        compose.onNode(hasText("Работа") and hasText("Сейчас · Рабочий")).assertExists()
    }

    /** Пересчёт индекса не должен возвращать длинный список к первому правилу. */
    @Test
    fun keepRoutePositionAfterDeferredEdit() {
        val original = client.data
        val extra =
            List(60) { index ->
                RouteGroup(
                    "Сервис $index",
                    listOf(RouteMember("domain", "app-$index.example")),
                    target = "direct",
                )
            }
        try {
            runBlocking(Dispatchers.Main) {
                client.save(original.copy(groups = original.groups + extra))
            }
            simulateConnected()
            click("Маршруты")
            awaitText("Видео")
            compose.onNode(hasScrollToIndexAction()).performScrollToIndex(40)
            compose.onNodeWithText("Сервис 37").assertIsDisplayed()
            val saved = client.data
            val edited = extra[37].copy(items = listOf(RouteMember("domain", "edited.example")))
            runBlocking(Dispatchers.Main) {
                client.save(
                    saved.copy(
                        groups = saved.groups.map { if (it.id == edited.id) edited else it }
                    ),
                    deferred = true,
                )
            }
            compose.waitUntil(15_000) {
                client.savedPlan?.settings?.revision == client.data.revision
            }
            compose.onNodeWithText("edited.example").assertIsDisplayed()
        } finally {
            restore(original)
        }
    }

    /** Условия перенесены, а идентификаторы обеих групп сохранены до перезапуска VPN. */
    @Test
    fun movedServiceDoesNotInheritTheOldExit() {
        val original = client.data
        val (video, work, bank) = original.groups
        val moved = video.items.first()
        val next =
            original.copy(
                groups =
                    listOf(
                        video.copy(items = video.items - moved),
                        work.copy(items = work.items + moved),
                        bank,
                    )
            )
        simulateConnected()
        runBlocking(Dispatchers.Main) { client.save(next, deferred = true) }
        click("Маршруты")
        awaitText("Сейчас · Напрямую")
        compose.onNodeWithText("Видео").assertExists()
        compose.onNodeWithText("Работа").assertExists()
        compose.onNodeWithText("Сейчас · Франкфурт").assertDoesNotExist()
        compose.onNodeWithText("Сейчас · Рабочий").assertDoesNotExist()
        snapshot("saved-members")
        click("Обзор")
        awaitText("Видео")
        click("Видео")
        awaitText("Состав группы изменился", partial = true)
        compose.onNodeWithText("203.0.113.42").assertExists()
        compose.onNodeWithText("Сменить сервер").assertDoesNotExist()
        compose
            .onNode(
                hasText("Проверить маршрут") and hasAnyAncestor(isDialog()) and hasClickAction()
            )
            .performScrollTo()
            .performClick()
        awaitText("СЕЙЧАС  /  Видео")
        awaitText("ПОСЛЕ ПЕРЕПОДКЛЮЧЕНИЯ  /  Работа")
        snapshot("moved-service", panel = true)
        check(client.pending && client.applied == original)
    }

    /** Справка открывается поверх маршрутов и возвращает к прежнему месту в списке. */
    @Test
    fun priorityScreenReturnsToRoutes() {
        click("Маршруты")
        compose.waitUntil(20_000) { client.savedPlan != null }
        val link = hasText("Порядок правил") and hasClickAction()
        compose.onNode(hasScrollToIndexAction()).performScrollToNode(link)
        compose.onNode(link).performClick()
        compose.onNodeWithText("Если подходят несколько правил, действует первое из списка.")
            .assertIsDisplayed()
        compose.runOnIdle { check(client.sheets.current?.fullScreen == true) }
        compose.onNodeWithContentDescription("Назад").performClick()
        compose.onNode(link).assertIsDisplayed()
        compose.onNodeWithContentDescription("Маршруты").assertIsSelected()
        compose.runOnIdle { check(client.page == Section.Routes && client.sheets.current == null) }
    }

    /** Проверить короткий диалог, прокрутку длинного текста и возврат по стеку экранов. */
    @Test
    fun longTitleAndLicenses() {
        val title = "Выбрать «" + "Длинное название ".repeat(7).trim() + "»?"
        compose.runOnIdle { client.launch { client.sheets.info(title, "Тест длинного заголовка") } }
        compose.onNodeWithText("Понятно").assertIsDisplayed()
        compose.runOnIdle { check(client.sheets.current?.compact == true) }
        compose.onNodeWithText("Понятно").performClick()
        compose.onNodeWithContentDescription("Настройки и действия").performClick()
        compose.onNodeWithText("О приложении").performScrollTo().performClick()
        click("Лицензии")
        compose.waitUntil(20_000) { client.sheets.current?.title == "Лицензии" }
        val text = compose.onNode(hasScrollToIndexAction() and hasAnyAncestor(isDialog()))
        text.performScrollToNode(hasText("GNU GENERAL PUBLIC LICENSE", substring = true))
        click("Понятно")
        click("Готово")
        compose.onNodeWithText("Настройки и действия").performTouchInput {
            swipe(center, center.copy(y = center.y + 950f), durationMillis = 180)
        }
        // Смахивание не должно закрывать экран или отменять вложенный шаг.
        compose.runOnIdle {
            check(client.sheets.current?.title == "Настройки и действия")
            check(client.sheets.current?.fullScreen == true)
        }
        compose.onNodeWithContentDescription("Назад").performClick()
        compose.waitUntil(10_000) { client.sheets.current == null }
    }

    /** Вернуть исходные тестовые данные с учётом ревизии последнего сохранения. */
    private fun restore(original: ClientSettings) {
        compose.runOnIdle { client.sheets.dismiss() }
        runBlocking(Dispatchers.Main) {
            client.save(original.copy(revision = client.data.revision))
        }
    }

    /** Дождаться закрытия формы после записи или показать ошибку сценария. */
    private fun waitForCommit() {
        compose.waitUntil(30_000) {
            client.sheets.current == null || client.sheets.current?.error?.isNotEmpty() == true
        }
        check(client.sheets.current == null) { client.sheets.current?.error.orEmpty() }
    }

    /** Нажать видимое действие по подписи или полному названию для TalkBack. */
    private fun click(label: String) {
        val target =
            compose.onNode((hasText(label) or hasContentDescription(label)) and hasClickAction())
        if (!target.isDisplayed()) target.performScrollTo()
        target.performClick()
    }

    /** Дождаться загрузки содержимого, которое готовится вне потока интерфейса. */
    private fun awaitText(label: String, partial: Boolean = false) {
        compose.waitUntil(25_000) {
            compose
                .onAllNodesWithText(label, substring = partial)
                .fetchSemanticsNodes()
                .isNotEmpty()
        }
    }

    /** Передать экрану показания вымышленных выходов без запуска реального VPN. */
    private fun simulateConnected() {
        compose.runOnIdle {
            val state =
                Status(
                    running = true,
                    title = "Подключено",
                    decisions =
                        mapOf(
                            "demo-video" to RouteDecision("demo-de", "Минимальная задержка"),
                            "demo-office" to RouteDecision("demo-work", "Назначено группе"),
                            "demo-bank" to RouteDecision(ExitRoute.DIRECT, "Напрямую"),
                            ExitRoute.DEFAULT to RouteDecision(ExitRoute.DIRECT, "Напрямую"),
                        ),
                    revision = client.data.revision,
                    checks =
                        mapOf(
                            "demo-de" to ExitReading(34, "203.0.113.42", "DE"),
                            "demo-work" to ExitReading(71, "203.0.113.43", "NL"),
                            ExitRoute.DIRECT to ExitReading(13, "203.0.113.44", "US"),
                        ),
                )
            client.applySession(state, client.data)
        }
    }

    /** Заполнить только пустые дни воспроизводимыми значениями в байтах. */
    private fun seedHistory() {
        val today = LocalDate.now()
        val archive = Vault.traffic(client.context)
        // Тест может начаться до полуночи, а экран прочитать статистику после смены дня.
        val existing = archive.range(today.minusDays(24), today.plusDays(1))
        existing.forEachIndexed { index, day ->
            if (day.rows.isNotEmpty()) return@forEachIndexed
            val units = (if (!day.day.isBefore(today)) 240 else 25 + index * 133 % 192) * 1_000_000L
            fun add(key: TrafficKey, total: Long) {
                val up = total / 8
                day.rows[key] = TrafficRow(key, up = up, down = total - up)
            }
            add(TrafficKey("proxy", "demo-work", "demo-office", "Работа", "chatgpt", null), units)
            add(TrafficKey("vpn", "demo-de", "demo-video", "Видео", "youtube", null), units * 36)
            add(TrafficKey("direct", ExitRoute.DIRECT, "demo-bank", "Банк", null, null), units / 10)
            archive.add(day)
        }
        compose.runOnIdle { client.refreshTraffic++ }
    }

    /** Только тестовые экраны. В снимки не входят QR, редакторы профилей и данные авторизации. */
    private fun snapshot(name: String, panel: Boolean = false) {
        if (InstrumentationRegistry.getArguments().getString("screenshots") != "true") return
        compose.waitForIdle()
        if (panel)
            check(
                name in
                    setOf(
                        "catalog",
                        "catalog-review",
                        "catalog-partial",
                        "catalog-addresses",
                        "route-check",
                        "moved-service",
                    )
            )
        else check(client.sheets.current == null)
        val folder = checkNotNull(client.context.getExternalFilesDir("screens"))
        val node = if (panel) compose.onNode(isDialog()) else compose.onRoot()
        val bitmap = node.captureToImage().asAndroidBitmap()
        File(folder, "$name.png").outputStream().use {
            check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it))
        }
    }
}
