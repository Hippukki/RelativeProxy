// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.widget.ScrollView
import java.text.DateFormat
import java.util.Date

/**
 * Сопоставить введённый адрес или приложение с действующим снимком без запроса к сайту.
 *
 * @param sample Начальная группа для примера, если проверка открыта из её строки.
 */
internal fun Main.verifyRoute(sample: RouteGroup? = null) {
    val snapshot = applied
    val plan = SessionPlan(snapshot)
    val first = sample?.items?.firstOrNull()
    val address =
        when (first?.kind) {
            "service" ->
                runCatching {
                        ServiceCatalog.read(snapshot.catalog).get(first.name).domains.firstOrNull()
                    }
                    .getOrNull()
            "domain" -> first.name
            else -> null
        }
    val body = column()
    body.setPadding(dp(20), 0, dp(20), dp(10))
    val host =
        body.field(
            "Сайт или адрес доставки",
            "Например, r1.googlevideo.com",
            address.orEmpty(),
            2048,
        )
    var app = first?.takeIf { it.kind == "android" }?.name
    val choose = body.add(button("") {}, top = 8)
    body.note("Достаточно одного поля. Введённый сайт не открывается.")
    body.section("Прогноз по правилам")
    val output = body.add(label("", 16, Mint, true), top = 7)
    val reason = body.add(label("", 14, Soft), top = 7)
    val estimate = body.add(label("", 14, Text), top = 7)
    body.section("Последний ответ в этой сессии")
    val observed = body.add(label("Нет данных", 14, Soft), top = 6)
    body.note(
        "Собственный DNS, скрытое имя сервера и повторное использование соединения могут мешать распознаванию. Расчёт на файл исключает служебный расход."
    )
    val dialog =
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle("Проверить маршрут")
                .setView(ScrollView(this).apply { addView(body) })
                .setNegativeButton("Закрыть", null)
                .setPositiveButton("Изменить правило", null)
        )
    val edit = dialog.getButton(-1)
    fun check() {
        edit.isEnabled = false
        choose.text = app?.let { installed[it] ?: it } ?: "Выбрать приложение"
        val value = host.text.toString().trim()
        reason.text = ""
        estimate.text = ""
        observed.text = "Нет подходящих наблюдений."
        if (app == null && value.isEmpty()) {
            output.text = "Укажите домен или приложение."
            return
        }
        val site =
            try {
                value.takeIf { it.isNotBlank() }?.let { domain(it) }
            } catch (_: Exception) {
                output.text = "Проверьте домен."
                return
            }
        if (app in snapshot.excludedApps) {
            output.text = "Вне системного VPN"
            reason.text = "Приложение исключено из VPN. " + Tunnel.state.exclusionNotice()
            output.setTextColor(if (Tunnel.state.lockdown == true) Rose else Mint)
            estimate.text = "Расход вне VPN не учитывается."
            observed.text = "Исключённые приложения не наблюдаются."
            return
        }
        val state = Tunnel.state
        val match = plan.index.match(app, site)
        val route = plan.routes.single { it.id == match.group.id }
        val decision =
            plan.choose(
                route,
                if (state.running) state.checks.mapValues { it.value.milliseconds } else null,
                state.selections[route.id],
                if (state.running) state.capped else Vault.traffic(this).closed(snapshot),
                System.currentTimeMillis() / 1000,
                if (state.running) state.checks.mapValues { it.value.country } else null,
            )
        val id = decision.selected
        val multi = !state.running && decision.alternatives.isNotEmpty()
        val country = state.checks[id]?.country?.let { Status(countryCode = it).countryWithFlag }
        val title = if (multi) snapshot.target(match.group) else plan.describe(id)
        output.text = match.group.name + " → " + title + (country?.let { " · " + it } ?: "")
        output.setTextColor(if (id == ExitRoute.BLOCK) Rose else Mint)
        reason.text =
            match.reason() +
                " " +
                decision.reason +
                (if (decision.alternatives.isEmpty()) ""
                else
                    "\nДругие разрешённые выходы · " +
                        decision.alternatives.joinToString { plan.describe(it) }) +
                if (state.running) " " else "\nТуннель отключён. Это прогноз после подключения."
        estimate.text =
            if (
                multi && route.servers.map { plan.servers.getValue(it).isProxy }.distinct().size > 1
            )
                "Расход на файл 1 ГБ составит 0 или около 1 ГБ в зависимости от выбранного выхода."
            else plan.estimate(id)
        Tunnel.tracker?.last(site, app)?.let { record ->
            observed.text =
                DateFormat.getDateTimeInstance().format(Date(record.time * 1000)) +
                    " · " +
                    (plan.groups.find { it.id == record.group }?.name ?: "Прежняя группа") +
                    " → " +
                    plan.describe(record.exit)
        }
        edit.isEnabled =
            (!snapshot.single || match.group.alwaysDirect) && snapshot.revision == editing.revision
        edit.setOnClickListener {
            dialog.dismiss()
            editGroup(match.group)
        }
    }
    choose.setOnClickListener {
        val available =
            listOf("" to "Без приложения") +
                installed.entries
                    .sortedBy { it.value.lowercase() }
                    .map { it.key to (it.value + "\n" + it.key) }
        pick("Приложение", available, listOf(app.orEmpty()), true) { answer ->
            app = answer.single().ifEmpty { null }
            check()
        }
    }
    host.watchText { check() }
    check()
}
