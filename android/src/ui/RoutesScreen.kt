// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Intent
import android.net.Uri
import android.widget.LinearLayout
import kotlin.concurrent.thread

/** Показать общий маршрут, явно связанные сервисы и состояние назначений в текущей сессии. */
internal fun Main.renderRoutes(body: LinearLayout) =
    with(body) {
        val snapshot = editing
        val catalog = ServiceCatalog.read(snapshot.catalog)
        add(button("＋  Добавить маршрут", true) { editGroup() }, top = 12)
        add(button("Проверить маршрут", false, Mint) { verifyRoute() }, top = 8)
        if (Tunnel.state.running)
            note(
                if (applied.revision == snapshot.revision)
                    "Изменения вступят в силу при следующем подключении."
                else "Ожидает переподключения. Текущая сессия использует прежние правила."
            )
        if (snapshot.single) {
            note("Сейчас выбран режим одного подключения. Группы сохранены.")
            add(
                button("Вернуться к правилам") { reviewRoutes(snapshot.copy(single = false)) },
                top = 6,
            )
        }
        fun rowFor(g: RouteGroup) {
            val current = Tunnel.state.selections[g.id]
            val active =
                if (current == null) ""
                else
                    "\nСейчас · " +
                        when (current) {
                            ExitRoute.BLOCK -> "Остановлено"
                            ExitRoute.DIRECT -> "Напрямую"
                            else ->
                                applied.connections.find { it.id == current }?.name
                                    ?: "Сервер изменился"
                        }
            val text =
                if (g.id == ExitRoute.DEFAULT) snapshot.target(g)
                else members(g, catalog) + "\n→ " + snapshot.target(g)
            item(g.name, text + active, current != null && current != ExitRoute.BLOCK) {
                if (g.id == ExitRoute.DEFAULT) editGroup(g)
                else
                    menu(
                        g.name,
                        listOf(
                            "Изменить" to { editGroup(g) },
                            "Проверить маршрут" to { verifyRoute(g) },
                            "Удалить" to
                                {
                                    reviewRoutes(snapshot.copy(groups = snapshot.groups - g))
                                },
                        ),
                    )
            }
        }
        rowFor(snapshot.rest)
        section("Группы и исключения")
        if (snapshot.groups.isEmpty())
            note(
                "Для одного подключения группы не нужны. Выберите несколько сервисов, если у них общий выход."
            )
        snapshot.groups.forEach(::rowFor)
        item("Каталог сервисов", "Состав, ограничения и обновление · версия " + catalog.version) {
            showCatalog(catalog, true)
        }
        exclusions(body, snapshot)
        undoRoutes?.let { old ->
            add(
                button("Отменить последнее изменение") {
                    reviewRoutes(
                        snapshot.copy(
                            single = old.single,
                            groups = old.groups,
                            rest = old.rest,
                            pools = old.pools,
                            catalog = old.catalog,
                            excludedApps = old.excludedApps,
                        )
                    )
                },
                top = 10,
            )
        }
        note(
            "Всегда напрямую → самый точный домен → приложение → остальной трафик. При невозможности определить программу защищённое соединение может быть остановлено."
        )
    }

/** Показать состав наборов и разрешить выбор файла с обновлением. */
internal fun Main.showCatalog(catalog: ServiceCatalog, update: Boolean) {
    val actions = mutableListOf<Pair<String, () -> Unit>>()
    if (update) {
        actions +=
            "Обновить из файла services.json" to
                {
                    runCatching {
                            startActivityForResult(
                                Intent(Intent.ACTION_OPEN_DOCUMENT).apply {
                                    type = "*/*"
                                    addCategory(Intent.CATEGORY_OPENABLE)
                                },
                                REQUEST_CATALOG,
                            )
                        }
                        .onFailure { say("Не удалось открыть список файлов.") }
                    Unit
                }
        if (ServiceCatalog.read(null).version > catalog.version)
            actions +=
                "Сравнить с новой встроенной версией" to { compareCatalog(ServiceCatalog.builtIn) }
    }
    actions +=
        catalog.services.map { item -> item.name to { info("Состав набора", item.description()) } }
    menu("Каталог · " + catalog.version, actions)
}

/** Прочитать ограниченное обновление только из выбранного пользователем документа. */
internal fun Main.importCatalog(uri: Uri) {
    if (uri.scheme != "content") {
        say("Выберите документ JSON.")
        return
    }
    thread(name = "catalog") {
        val value =
            runCatching {
                    requireNotNull(contentResolver.openInputStream(uri)).use { input ->
                        val out = java.io.ByteArrayOutputStream()
                        val block = ByteArray(8192)
                        while (true) {
                            val n = input.read(block)
                            if (n < 0) break
                            require(out.size() + n <= ServiceCatalog.MAX_BYTES)
                            out.write(block, 0, n)
                        }
                        SubscriptionParser.decode(out.toByteArray())
                    }
                }
                .getOrNull()
        runOnUiThread {
            if (isDestroyed || isFinishing) return@runOnUiThread
            if (value == null) say("Не удалось прочитать каталог. Максимальный размер — 1 МиБ.")
            else compareCatalog(value)
        }
    }
}

/** Проверить текущие ссылки и перечислить изменения перед сохранением. */
private fun Main.compareCatalog(text: String) {
    try {
        val before = editing
        val changes =
            ServiceCatalog.read(before.catalog).describeUpdate(before, ServiceCatalog.read(text))
        confirm(
            "Изменения каталога",
            changes + "\nРучные правила сохранятся. Пересечения потребуют явного выбора.",
            "Далее",
        ) {
            reviewRoutes(before.copy(catalog = text))
        }
    } catch (e: DisplayIssue) {
        say(e.message.orEmpty())
    }
}

/** Предложить выбор между равноценными назначениями и явно подтвердить последствия применения. */
internal fun Main.reviewRoutes(change: ClientSettings, focus: String? = null) {
    val before = editing
    val draft =
        if (
            change.catalog == null &&
                change.groups.any { g -> g.items.any { it.kind == "service" } }
        )
            change.copy(catalog = ServiceCatalog.builtIn)
        else change
    try {
        RuleIndex(draft.allGroups, ServiceCatalog.read(draft.catalog))
    } catch (e: RuleConflict) {
        val note =
            if (e.first.services.isNotEmpty())
                "Для общего адреса будет добавлено ручное исключение."
            else "Запись перейдёт в выбранную группу. Пустая группа удалится."
        menu(
            e.message.orEmpty() + "\n" + note,
            listOf(e.first, e.second).map { option ->
                ("Оставить в «" + option.group.name + "»") to
                    {
                        runCatching { reviewRoutes(e.resolve(draft, option.group.id), focus) }
                            .onFailure { say("Проверьте состав групп.") }
                        Unit
                    }
            } + ("Отмена" to {}),
        )
        return
    } catch (e: Exception) {
        say((e as? DisplayIssue)?.message ?: "Проверьте правила и каталог.")
        return
    }
    val conflict = draft.allGroups.find { !it.paused && draft.overlapsBackup(it) }
    if (conflict != null) {
        say(
            "В группе «" +
                conflict.name +
                "» резерв совпадает с основным выходом. Выберите другой сервер."
        )
        return
    }
    val changedPools = draft.pools.filterNot { it in before.pools }.map { it.id }.toSet()
    val plan = SessionPlan(draft)
    val catalog = ServiceCatalog.read(draft.catalog)
    val message = buildString {
        append(exclusionChanges(before, draft))
        if (before.single && !draft.single) append("Возврат к работе по правилам.\n\n")
        for (g in draft.allGroups) {
            if (
                g in before.allGroups &&
                    g.ref !in changedPools &&
                    (before.catalog ?: ServiceCatalog.builtIn) ==
                        (draft.catalog ?: ServiceCatalog.builtIn) &&
                    g.id != focus &&
                    before.single == draft.single
            )
                continue
            val excluded = g.items.filter { it.kind == "android" && it.name in draft.excludedApps }
            if (excluded.isNotEmpty())
                append(
                    "Вне VPN, правило не действует · " +
                        excluded.joinToString { installed[it.name] ?: it.name } +
                        "\n"
                )
            append(g.name + " → " + draft.target(g) + "\n" + draft.failure(g) + "\n")
            if (g.items.isNotEmpty()) append("Состав · " + members(g, catalog) + "\n")
            val r = plan.routes.find { it.id == g.id }
            if (g.target == "pool" && r != null && r.servers.isNotEmpty())
                append("Разрешены · " + r.servers.joinToString { plan.describe(it) } + "\n")
            if (r != null && r.servers.any { plan.servers.getValue(it).isProxy })
                append("Может расходоваться платный пакет прокси.\n")
            if (r != null && r.servers.isEmpty() && !r.allowDirect)
                append("Нет разрешённого выхода. Передача остановится.\n")
            append("\n")
        }
        for (g in before.groups) if (draft.groups.none { it.id == g.id })
            append(
                "Удаляется «" + g.name + "». Для записей будут действовать оставшиеся правила.\n"
            )
        if (Tunnel.state.running)
            append(
                "Текущая сессия останется без изменений. Новые правила вступят в силу при следующем подключении."
            )
        else
            append(
                "Применится при подключении. Смена сервера может прервать уже открытую передачу."
            )
    }
    confirm(
        "Перед применением",
        message,
        if (Tunnel.state.running) "Сохранить на следующий запуск" else "Применить",
    ) {
        Tunnel.validatePlan(applicationContext, plan) { success ->
            runOnUiThread {
                if (isDestroyed || isFinishing) return@runOnUiThread
                if (!success) {
                    say("Сетевой модуль отклонил изменения. Старые правила сохранены.")
                    return@runOnUiThread
                }
                if (save(draft, true)) {
                    undoRoutes = before
                    navigate(ROUTES_PAGE)
                }
            }
        }
    }
}
