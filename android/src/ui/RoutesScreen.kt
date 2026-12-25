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
        val state = Tunnel.state
        showRuleChanges(body, snapshot, state)
        val names = applied.connections.associate { it.id to it.name }
        /** Различить запланированное назначение и фактически работающий сервер. */
        fun showRules(groups: List<RouteGroup>) {
            if (groups.isEmpty()) return
            val list = card(7)
            for (group in groups) {
                val current = state.selections[group.id]
                val subtitle =
                    if (group.id == ExitRoute.DEFAULT) "Без своего правила"
                    else members(group, catalog)
                val badge =
                    routeLine(list, group, subtitle, snapshot.ruleLabel(group)) {
                        if (group.id == ExitRoute.DEFAULT) editGroup(group)
                        else showRouteActions(snapshot, group)
                    }
                if (current != null) {
                    badge.visibility = android.view.View.VISIBLE
                    badge.text = "Сейчас · " + activeExit(current, names)
                    badge.setTextColor(if (current == ExitRoute.BLOCK) Rose else Soft)
                }
            }
        }
        showRules(listOf(snapshot.rest))
        heading(
            "Группы сервисов",
            link("Каталог", R.drawable.ic_layers) { showCatalog(catalog, true) },
        )
        val groups = snapshot.groups.filterNot { it.alwaysDirect }
        if (groups.isEmpty()) note("Нажмите «Добавить», чтобы выбрать сервисы с общим выходом.")
        showRules(groups)
        val exceptions = snapshot.groups.filter { it.alwaysDirect }
        if (exceptions.isNotEmpty()) {
            section("Особые правила")
            showRules(exceptions)
        }
        exclusions(body, snapshot)
        showUndo(body, snapshot)
        notice(
            "Всегда напрямую → самый точный домен → приложение → остальной трафик. " +
                "При невозможности определить программу защищённое соединение может быть остановлено."
        )
    }

/** Объяснить, чем сохранённые изменения и режим одного подключения отличаются от текущих правил. */
private fun Main.showRuleChanges(body: LinearLayout, snapshot: ClientSettings, state: Status) =
    with(body) {
        if (state.running)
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
    }

/** Восстановить только правила и исключения, сохранив актуальные профили и лимиты. */
private fun Main.showUndo(body: LinearLayout, snapshot: ClientSettings) {
    val old = undoRoutes ?: return
    body.add(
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

/** Определить подпись выхода по снимку действующего сеанса. */
private fun activeExit(id: String, names: Map<String, String>): String =
    when (id) {
        ExitRoute.BLOCK -> "Остановлено"
        ExitRoute.DIRECT -> "Напрямую"
        else -> names[id] ?: "Сервер изменился"
    }

/** Применять изменения только к версии, из которой пользователь открыл меню группы. */
private fun Main.showRouteActions(snapshot: ClientSettings, group: RouteGroup) {
    menu(
        group.name,
        listOf(
            "Изменить" to { editGroup(group) },
            "Проверить маршрут" to { verifyRoute(group) },
            "Удалить" to { reviewRoutes(snapshot.copy(groups = snapshot.groups - group)) },
        ),
        members(group, ServiceCatalog.read(snapshot.catalog)) +
            "\n" +
            snapshot.target(group) +
            "\n" +
            snapshot.failure(group),
        listOf(R.drawable.ic_edit, R.drawable.ic_search, R.drawable.ic_close),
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
                            val bytesRead = input.read(block)
                            if (bytesRead < 0) break
                            require(out.size() + bytesRead <= ServiceCatalog.MAX_BYTES)
                            out.write(block, 0, bytesRead)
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
    } catch (error: DisplayIssue) {
        say(error.message.orEmpty())
    }
}

/** Предложить выбор между равноценными назначениями и явно подтвердить последствия применения. */
internal fun Main.reviewRoutes(change: ClientSettings, focus: String? = null) {
    val before = editing
    val needsCatalog = change.groups.any { group -> group.items.any { it.kind == "service" } }
    val draft =
        if (change.catalog == null && needsCatalog) change.copy(catalog = ServiceCatalog.builtIn)
        else change
    val catalog: ServiceCatalog
    val plan: SessionPlan
    try {
        catalog = ServiceCatalog.read(draft.catalog)
        // В режиме одного подключения проверить и сохранённые правила для будущего включения.
        if (draft.single) RuleIndex(draft.allGroups, catalog)
        plan = SessionPlan(draft)
    } catch (conflict: RuleConflict) {
        resolveRouteConflict(conflict, draft, focus)
        return
    } catch (error: Exception) {
        say((error as? DisplayIssue)?.message ?: "Проверьте правила и каталог.")
        return
    }
    val conflict = draft.allGroups.find { !it.paused && draft.overlapsBackup(it) }
    if (conflict != null) {
        say(
            "В группе «${conflict.name}» резерв совпадает с основным выходом. Выберите другой сервер."
        )
        return
    }
    confirm(
        "Перед применением",
        routeChanges(before, plan, catalog, focus),
        if (Tunnel.state.running) "Сохранить на следующий запуск" else "Применить",
    ) {
        validateAndSaveRoutes(before, plan)
    }
}

/** Предложить только конфликтующие группы и повторить проверку после явного выбора. */
private fun Main.resolveRouteConflict(
    conflict: RuleConflict,
    draft: ClientSettings,
    focus: String?,
) {
    val note =
        if (conflict.first.services.isNotEmpty())
            "Для общего адреса будет добавлено ручное исключение."
        else "Запись перейдёт в выбранную группу. Пустая группа удалится."
    val options =
        listOf(conflict.first, conflict.second).map { option ->
            "Оставить в «${option.group.name}»" to
                {
                    runCatching { reviewRoutes(conflict.resolve(draft, option.group.id), focus) }
                        .onFailure { say("Проверьте состав групп.") }
                    Unit
                }
        }
    menu(conflict.message.orEmpty() + "\n" + note, options + ("Отмена" to {}))
}

/** Найти изменения состава, назначения, общего набора серверов и каталога. */
private fun ClientSettings.changedGroups(before: ClientSettings, focus: String?): List<RouteGroup> {
    val previous = before.allGroups.associateBy { it.id }
    val previousPools = before.pools.associateBy { it.id }
    val changedPools = pools.filter { previousPools[it.id] != it }.map { it.id }.toSet()
    val catalogChanged =
        (before.catalog ?: ServiceCatalog.builtIn) != (catalog ?: ServiceCatalog.builtIn)
    if (catalogChanged || before.single != single) return allGroups
    return allGroups.filter { group ->
        group.id == focus ||
            previous[group.id] != group ||
            group.target == "pool" && group.ref in changedPools ||
            group.target == "active" && before.activeId != activeId
    }
}

/** Составить краткий список последствий с отдельным предупреждением о переподключении. */
private fun Main.routeChanges(
    before: ClientSettings,
    plan: SessionPlan,
    catalog: ServiceCatalog,
    focus: String?,
): String = buildString {
    val draft = plan.settings
    append(exclusionChanges(before, draft))
    if (before.single && !draft.single) append("Возврат к работе по правилам.\n\n")
    val routes = plan.routes.associateBy { it.id }
    for (group in draft.changedGroups(before, focus)) {
        append(groupChanges(group, routes[group.id], plan, catalog))
        appendLine()
    }
    val remaining = draft.groups.map { it.id }.toSet()
    for (old in before.groups) {
        if (old.id !in remaining)
            appendLine("Удаляется «${old.name}». Для записей будут действовать оставшиеся правила.")
    }
    if (Tunnel.state.running)
        append(
            "Текущая сессия останется без изменений. Новые правила вступят в силу при следующем подключении."
        )
    else append("Применится при подключении. Смена сервера может прервать уже открытую передачу.")
}

/** Пояснить исключения, платные выходы и невозможность подключения для одной группы. */
private fun Main.groupChanges(
    group: RouteGroup,
    route: ExitRoute?,
    plan: SessionPlan,
    catalog: ServiceCatalog,
): String = buildString {
    val draft = plan.settings
    val excluded = group.items.filter { it.kind == "android" && it.name in draft.excludedApps }
    if (excluded.isNotEmpty())
        appendLine(
            "Вне VPN, правило не действует · " +
                excluded.joinToString { installed[it.name] ?: it.name }
        )
    appendLine(group.name + " → " + draft.target(group))
    appendLine(draft.failure(group))
    if (group.items.isNotEmpty()) appendLine("Состав · " + members(group, catalog))
    if (route == null) return@buildString
    if (group.target == "pool" && route.servers.isNotEmpty())
        appendLine("Разрешены · " + route.servers.joinToString { plan.describe(it) })
    if (route.servers.any { plan.servers.getValue(it).isProxy })
        appendLine("Может расходоваться платный пакет прокси.")
    if (route.servers.isEmpty() && !route.allowDirect)
        appendLine("Нет разрешённого выхода. Передача остановится.")
}

/** Принять новую ревизию после проверки конфигурации ядром, сохранив возможность отмены. */
private fun Main.validateAndSaveRoutes(before: ClientSettings, plan: SessionPlan) {
    Tunnel.validatePlan(applicationContext, plan) { success ->
        runOnUiThread {
            if (isDestroyed || isFinishing) return@runOnUiThread
            if (!success) {
                say("Сетевой модуль отклонил изменения. Старые правила сохранены.")
                return@runOnUiThread
            }
            if (save(plan.settings, true)) {
                undoRoutes = before
                navigate(ROUTES_PAGE)
            }
        }
    }
}
