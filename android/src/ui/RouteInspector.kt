// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.AlertDialog
import android.view.View
import android.widget.ScrollView
import java.text.DateFormat
import java.util.Date

/**
 * Сопоставить введённый адрес или приложение с действующим снимком без запроса к сайту.
 *
 * @param sample Начальная группа для примера, если проверка открыта из её строки.
 */
internal fun Main.verifyRoute(sample: RouteGroup? = null) = RouteInspector(this, sample).show()

/**
 * Прогноз по правилам действующей сессии и последний ответ для того же сайта и приложения.
 *
 * @param sample Группа, из которой открыли проверку.
 * @property screen Владелец защищённого диалога.
 */
private class RouteInspector(private val screen: Main, sample: RouteGroup?) {
    /** Снимок действующих назначений, включая исключения системного VPN. */
    private val snapshot = screen.applied

    /** Индекс приоритетов и разрешённых выходов. */
    private val plan = SessionPlan(snapshot)

    /**
     * Пока открыта проверка, переиспользовать индекс отложенных правил при обновлении измерений.
     */
    private var deferred: SessionPlan? = null

    /** Прокручиваемые поля и результаты проверки. */
    private val body =
        screen.column().apply { setPadding(screen.dp(20), 0, screen.dp(20), screen.dp(10)) }

    /** Идентификатор приложения или отсутствие фильтра. */
    private var app = sample?.items?.firstOrNull()?.takeIf { it.kind == "android" }?.name

    /** Сайт или адрес доставки для поиска по правилам. */
    private val host =
        body.field(
            "Сайт или адрес доставки",
            "Например, r1.googlevideo.com",
            initialDomain(sample?.items?.firstOrNull()),
            2048,
        )

    init {
        val samples =
            ServiceCatalog.read(snapshot.catalog)
                .services
                .filter { it.domains.isNotEmpty() }
                .take(3)
        for (pair in samples.chunked(if (screen.largeText) 2 else 3)) {
            val quick = body.add(screen.row(), top = 3)
            for (service in pair) {
                val command =
                    screen.link(service.name) {
                        app = null
                        host.setText(service.domains.first())
                        host.setSelection(host.text.length)
                    }
                quick.add(command, 0, weight = 1f)
            }
        }
    }

    /** Выбор приложения для проверки приоритета исключений. */
    private val choose = body.add(screen.button("") { chooseApp() }, top = 8)

    /** Подложка прогноза по действующим правилам. */
    private val prediction =
        body.card(top = 12, fill = Selected, border = 0xff285054.toInt()).apply {
            val pad = screen.dp(14)
            setPadding(pad, pad, pad, pad)
        }

    /** Название совпавшего правила. */
    private val category =
        prediction.add(screen.label("ПРОГНОЗ", 11, Mint, true).icon(R.drawable.ic_router, Mint, 15))

    /** Страна и тип подключения. */
    private val output = prediction.add(screen.label("", 17, Text, true), top = 7)

    /** Причина совпадения и разрешённые альтернативы. */
    private val reason = prediction.add(screen.label("", 13, Text), top = 7)

    /** Возможный расход пакета на файл. */
    private val estimate =
        body.add(screen.label("", 14, Mint, true), top = 10).apply {
            val pad = screen.dp(14)
            setPadding(pad, pad, pad, pad)
            background = screen.shape()
        }

    /** Показать отложенные изменения отдельно от текущего назначения и последнего ответа. */
    private val preview =
        body.add(screen.label("", 13, Sky), top = 9).apply { visibility = View.GONE }

    /** Последний фактический ответ с теми же условиями. */
    private val observed =
        body.run {
            section("Последний ответ в сеансе")
            add(screen.label("Нет данных", 14, Soft), top = 6)
        }

    /** Окно текущей проверки. */
    private lateinit var dialog: AlertDialog

    /** Вернуть первый известный адрес группы, если он ещё есть в действующем каталоге. */
    private fun initialDomain(first: RouteMember?): String =
        when (first?.kind) {
            "service" ->
                runCatching {
                        ServiceCatalog.read(snapshot.catalog).get(first.name).domains.firstOrNull()
                    }
                    .getOrNull()
                    .orEmpty()
            "domain" -> first.name
            else -> ""
        }

    /** Открыть прогноз и обновлять его при вводе без обращения к сайту. */
    fun show() {
        body.note(
            "Сайт не открывается. Оценка исключает служебный расход. Собственный DNS, скрытое имя сервера " +
                "и повторное использование соединения могут мешать распознаванию."
        )
        dialog =
            screen.secureDialog(
                AlertDialog.Builder(screen)
                    .setTitle("Проверить маршрут")
                    .setView(ScrollView(screen).apply { addView(body) })
                    .setNegativeButton("Закрыть", null)
                    .setPositiveButton(
                        if (screen.largeText) "Изменить" else "Изменить правило",
                        null,
                    )
            )
        host.watchText { check() }
        val refresh = { if (dialog.isShowing) check() }
        screen.refreshInspector = refresh
        dialog.setOnDismissListener {
            if (screen.refreshInspector === refresh) screen.refreshInspector = null
        }
        check()
    }

    /** Снять фильтр или выбрать пакет по видимому имени приложения. */
    private fun chooseApp() {
        val available =
            listOf("" to "Без приложения") +
                screen.installed.entries
                    .sortedBy { it.value.lowercase() }
                    .map { it.key to (it.value + "\n" + it.key) }
        screen.pick("Приложение", available, listOf(app.orEmpty()), true) { answer ->
            app = answer.single().ifEmpty { null }
            check()
        }
    }

    /** Очистить прошлый результат перед проверкой введённого домена или приложения. */
    private fun check() {
        val edit = clearPrediction()
        val value = host.text.toString().trim()
        if (screen.applied.revision != snapshot.revision) {
            output.text = "Назначения изменились. Откройте проверку заново."
            return
        }
        if (app == null && value.isEmpty()) {
            output.text = "Укажите домен или приложение."
            return
        }
        val site =
            try {
                value.takeIf { it.isNotBlank() }?.let { domain(it) }
            } catch (_: Exception) {
                output.text = "Проверьте домен."
                output.setTextColor(Amber)
                return
            }

        estimate.visibility = View.VISIBLE
        reason.visibility = View.VISIBLE
        val state = Tunnel.state
        if (state.running && snapshot.revision != screen.editing.revision) showPreview(site)
        if (app in snapshot.excludedApps) {
            showExcluded(state)
            return
        }
        val match = plan.index.match(app, site)
        showForecast(match, state)
        showObservation(site)
        edit.isEnabled =
            (!snapshot.single || match.group.alwaysDirect) &&
                snapshot.revision == screen.editing.revision
        edit.setOnClickListener { editRule(match.group) }
    }

    /** Снять ссылку на предыдущее правило до проверки нового ввода, в том числе пустого. */
    private fun clearPrediction(): android.widget.Button {
        val edit = dialog.getButton(AlertDialog.BUTTON_POSITIVE)
        edit.isEnabled = false
        edit.setOnClickListener(null)
        choose.text = app?.let { screen.installed[it] ?: it } ?: "Выбрать приложение"
        reason.text = ""
        estimate.text = ""
        observed.text = "Нет подходящих наблюдений."
        category.text = "ПРОГНОЗ ПО ПРАВИЛАМ"
        output.setTextColor(Text)
        estimate.setTextColor(Mint)
        estimate.visibility = View.GONE
        preview.visibility = View.GONE
        reason.visibility = View.GONE
        return edit
    }

    /** Исключение действует раньше правил. Расход и ответы такого приложения не видны. */
    private fun showExcluded(state: Status) {
        output.text = "Вне системного VPN"
        reason.text = "Приложение исключено из VPN. " + state.exclusionNotice()
        output.setTextColor(if (state.lockdown == true) Rose else Mint)
        estimate.text = "Расход вне VPN не учитывается."
        observed.text = "Исключённые приложения не наблюдаются."
    }

    /** Выбирать выход повторно можно только в прогнозе для незапущенного плана. */
    private fun SessionPlan.forecast(route: ExitRoute): RouteDecision =
        choose(
            route,
            null,
            null,
            Vault.traffic(screen).closed(settings),
            System.currentTimeMillis() / 1000,
        )

    /** Проверить тот же ввод по сохранённой ревизии без результатов проверок работающего сеанса. */
    private fun showPreview(site: String?) {
        val saved = screen.editing
        val title = "После переподключения"
        preview.visibility = View.VISIBLE
        if (app in saved.excludedApps) {
            preview.text = "$title · вне системного VPN"
            return
        }
        val future =
            deferred?.takeIf { it.settings.revision == saved.revision }
                ?: SessionPlan(saved).also { deferred = it }
        val group = future.index.match(app, site).group
        val decision = future.forecast(future.routes.single { it.id == group.id })
        val detail =
            if (decision.alternatives.isEmpty())
                future.describe(decision.selected) + "\n" + future.estimate(decision.selected)
            else saved.target(group) + "\n" + decision.reason
        preview.text = "$title · ${group.name}\n$detail"
    }

    /** Объяснить выбор сервера, допустимые замены и оценку трафика. */
    private fun showForecast(match: RuleMatch, state: Status) {
        val route = plan.routes.single { it.id == match.group.id }
        val decision =
            if (state.running) state.decisionFor(snapshot, route.id) else plan.forecast(route)
        val prefix = if (state.running) "СЕЙЧАС" else "ПРОГНОЗ"
        category.text = "$prefix  /  ${match.group.name}"
        if (decision == null || decision.pending) {
            output.text = "Проверка…"
            reason.text = "Ждём подтверждения выхода."
            estimate.visibility = View.GONE
            return
        }
        val id = decision.selected
        val multi = !state.running && decision.alternatives.isNotEmpty()
        val profile = snapshot.connections.find { it.id == id }
        val country =
            state.checks[id]
                ?.takeIf { it.available }
                ?.country
                ?.let { Status(countryCode = it).countryWithFlag }
        output.text =
            when {
                multi -> snapshot.target(match.group)
                country != null && profile != null ->
                    (if (profile.server.isProxy) "Прокси" else "VPN") + " · " + country
                else -> plan.describe(id)
            }
        output.setTextColor(if (id == ExitRoute.BLOCK) Rose else Text)
        reason.text = buildString {
            if (country != null && profile != null)
                appendLine(profile.name + " · " + profile.server.description)
            append(match.reason() + " " + snapshot.stopReason(decision))
            if (decision.alternatives.isNotEmpty())
                append(
                    "\nДругие выходы · " + decision.alternatives.joinToString { plan.describe(it) }
                )
            if (!state.running) append("\nТуннель отключён. Это прогноз после подключения.")
        }
        showEstimate(route, decision, multi, profile)
    }

    /** При неоднозначном выборе из разных типов серверов не обещать нулевой расход. */
    private fun showEstimate(
        route: ExitRoute,
        decision: RouteDecision,
        multi: Boolean,
        profile: ConnectionRecord?,
    ) {
        val mixed =
            multi && route.servers.map { plan.servers.getValue(it).isProxy }.distinct().size > 1
        estimate.setTextColor(if (mixed || profile?.server?.isProxy == true) Amber else Mint)
        estimate.text =
            if (mixed)
                "Расход на файл 1 ГБ составит 0 или около 1 ГБ в зависимости от выбранного выхода."
            else plan.estimate(decision.selected)
    }

    /** Найти ответ, совпадающий со всеми указанными условиями. */
    private fun showObservation(site: String?) {
        val record = Tunnel.tracker?.last(site, app) ?: return
        val time = DateFormat.getDateTimeInstance().format(Date(record.time * 1000))
        val group = plan.groupsById[record.group]?.name ?: "Прежняя группа"
        observed.text = time + " · " + group + " → " + plan.describe(record.exit)
    }

    /** Отказаться от редактирования по устаревшей ревизии, даже если просмотр ещё открыт. */
    private fun editRule(group: RouteGroup) {
        if (
            snapshot.revision != screen.editing.revision ||
                snapshot.revision != screen.applied.revision
        ) {
            check()
            screen.say("Настройки изменились. Откройте проверку заново.")
            return
        }
        dialog.dismiss()
        screen.editGroup(group)
    }
}
