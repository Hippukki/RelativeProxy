package app.relativeproxy

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.*
import kotlin.concurrent.thread

private const val Amber = 0xffffbf6e.toInt()
private const val EXPORT = 1

private val Severity.accent
    get() =
        when (this) {
            Severity.INFO -> Mint
            Severity.WARNING -> Amber
            Severity.ERROR -> Rose
        }

private fun LogRow.field(key: String) =
    fields.split(' ').firstOrNull { it.startsWith("$key=") }?.substringAfter('=')

private fun LogRow.title() =
    when (event) {
        "AppStart" -> "Клиент запущен"
        "Connecting" -> "Подключение"
        "VpnStart" -> "Настройки VPN"
        "VpnStartFailed" -> "Ошибка подключения"
        "ConfigChecked" -> "Конфигурация проверена"
        "TunnelReady" -> "Туннель запущен"
        "NetworkChanged" -> "Смена сети"
        "NetworkLost" -> "Нет сети"
        "NetworkUpdateFailed" -> "Ошибка смены сети"
        "PermissionDenied",
        "PermissionRevoked" -> "Нет разрешения на VPN"
        "ProbeOk" -> "Проверка связи пройдена"
        "ProbeFailed" -> "Связь не подтверждена"
        "Traffic" -> "Статистика соединений"
        "Stopped" -> "Отключено"
        "HttpStatus" -> "Ответ прокси  ·  " + field("code")
        "Timeout" -> "Время ожидания истекло"
        "Reset",
        "Aborted" -> "Соединение прервано"
        "BrokenPipe",
        "Closed" -> "Соединение закрыто"
        "Unreachable" -> "Адрес недоступен"
        "Refused" -> "Соединение отклонено"
        "Certificate" -> "Ошибка сертификата"
        "DnsFailure" -> "Ошибка DNS"
        "TlsHandshake" -> "Ошибка согласования TLS"
        "MissingDnsMapping" -> "Адрес устарел"
        "EngineMessage",
        "Failed" -> "Событие сетевого модуля"
        "RouteRejected" -> "Блокировка по правилу"
        "MeterDisconnected",
        "MeterStartFailed" -> "Счётчики недоступны"
        "VaultWriteFailed",
        "VaultReadFailed" -> "Ошибка хранилища"
        "ImportComplete" -> "Импорт завершён"
        "ImportFailed",
        "ImportRejected" -> "Ошибка импорта"
        "LatencyUnavailable" -> "Пинг недоступен"
        "LogOverflow",
        "LogReadFailed" -> "Журнал неполный"
        else -> event
    }

private fun LogRow.detail(): String {
    val endpoint = field("domain") ?: field("target")
    val route =
        when (field("route")) {
            "proxy" -> "Прокси"
            "direct" -> "Напрямую"
            else -> null
        }
    return when (event) {
        "AppStart" -> "Версия " + field("version") + "  ·  Android API " + field("api")
        "VpnStart" -> "Сайтов " + field("domains") + "  ·  Приложений " + field("apps")
        "Traffic" ->
            "Прокси " +
                field("proxyAttempts") +
                "  ·  Напрямую " +
                field("directAttempts") +
                "  ·  Со сбоями " +
                field("affectedFlows")
        "NetworkChanged" -> field("type").orEmpty()
        "ProbeOk",
        "ProbeFailed" ->
            field("ms") +
                " мс  ·  Успешно " +
                field("probesOk") +
                "  ·  Сбоев " +
                field("probesFailed")
        else ->
            listOfNotNull(
                    endpoint,
                    route,
                    field("network")?.uppercase(),
                    field("query"),
                    field("age"),
                    field("cause"),
                )
                .joinToString("  ·  ")
                .ifEmpty { "Сеанс  ·  $session" }
    }
}

class JournalActivity : Activity() {
    private val handler = Handler(Looper.getMainLooper())
    private val adapter = EventsAdapter()
    private val filters = mutableListOf<TextView>()
    private lateinit var list: ListView
    private lateinit var export: TextView
    private lateinit var hint: TextView
    private var selected = 0
    private var latest: LogRow? = null
    private val labels = listOf("Все", "Инфо", "Внимание", "Ошибки")
    private val refresh =
        object : Runnable {
            override fun run() {
                if (list.firstVisiblePosition == 0) update(false)
                handler.postDelayed(this, 1200)
            }
        }

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        selected = state?.getInt("filter") ?: 0
        val root = FrameLayout(this)
        insets(root)
        val body = column()
        body.setPadding(dp(18), dp(12), dp(18), dp(18))
        root.addView(
            body,
            FrameLayout.LayoutParams(
                minOf(resources.displayMetrics.widthPixels, dp(650)),
                Full,
                Gravity.CENTER_HORIZONTAL,
            ),
        )
        val header = body.add(row())
        header.add(button("‹") { finish() }.apply { contentDescription = "Назад" }, dp(48))
        header.add(label("Журнал подключений", 20, Text, true), 0, left = 12, weight = 1f)
        body.add(label("До 300 последних событий  ·  Время в UTC", 13, Hint), top = 10)
        val tabs = body.add(row(), top = 14)
        labels.forEachIndexed { index, text ->
            val filter =
                button(text) {
                        selected = index
                        update(true)
                    }
                    .apply {
                        textSize = 12f
                        setPadding(dp(1), dp(6), dp(1), dp(6))
                    }
            filters.add(
                tabs.add(
                    filter,
                    0,
                    left = if (index == 0) 0 else 5,
                    weight =
                        when (index) {
                            0 -> 0.8f
                            2 -> 1.32f
                            else -> 1f
                        },
                )
            )
        }
        val panel = body.add(FrameLayout(this), Full, 0, top = 14, weight = 1f)
        panel.background = shape()
        panel.setPadding(dp(10), dp(5), dp(10), dp(5))
        val empty = label("Нет событий этого уровня", 15, Soft).apply { gravity = Gravity.CENTER }
        panel.addView(empty)
        list =
            ListView(this).apply {
                divider = ColorDrawable(Border)
                dividerHeight = dp(1)
                selector = ColorDrawable(Selected)
                emptyView = empty
                adapter = this@JournalActivity.adapter
                setOnItemClickListener { _, _, index, _ ->
                    showDetails(this@JournalActivity.adapter.rows[index])
                }
            }
        panel.addView(list)
        hint = body.add(label("", 13, Soft), top = 10)
        export = body.add(button("Сохранить журнал", true) { chooseFile() }, top = 10)
        setContentView(root)
        update(true)
    }

    private fun update(force: Boolean) {
        hint.text =
            if (journal.failed) "Не все события записаны. Проверьте свободное место."
            else "Файл содержит домены и IP. Экспорт включает все уровни."
        val records = journal.entries()
        if (!force && latest == records.firstOrNull()) return
        latest = records.firstOrNull()
        val levels = listOf(null, Severity.INFO, Severity.WARNING, Severity.ERROR)
        filters.forEachIndexed { index, button ->
            val color = levels[index]?.accent ?: Mint
            val count =
                if (index == 0) records.size else records.count { it.level == levels[index] }
            button.text = labels[index] + "\n" + count
            button.setTextColor(if (index == 0 && selected != 0) Soft else color)
            button.background =
                if (selected == index) shape(Selected, 12, color) else shape(Panel, 12)
            button.isSelected = selected == index
        }
        adapter.rows = records.filter { selected == 0 || it.level == levels[selected] }
        adapter.notifyDataSetChanged()
        if (force) list.setSelection(0)
    }

    private fun showDetails(record: LogRow) {
        val content =
            label(
                record.utc +
                    "\n" +
                    record.level +
                    "\n" +
                    record.event +
                    "\n" +
                    record.fields.replace(" ", "\n") +
                    "\nsession=" +
                    record.session,
                14,
                Soft,
            )
        content.typeface = Typeface.MONOSPACE
        content.setPadding(dp(22), dp(12), dp(22), dp(8))
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle(record.title())
                .setView(ScrollView(this).apply { addView(content) })
                .setPositiveButton("Закрыть", null)
        )
    }

    private fun chooseFile() {
        val save =
            Intent(Intent.ACTION_CREATE_DOCUMENT).apply {
                addCategory(Intent.CATEGORY_OPENABLE)
                type = "text/plain"
                putExtra(Intent.EXTRA_TITLE, "RelativeProxy-Android.txt")
            }
        runCatching { startActivityForResult(save, EXPORT) }
            .onFailure { toast("Не удалось открыть выбор файла.") }
    }

    override fun onActivityResult(request: Int, result: Int, intent: Intent?) {
        super.onActivityResult(request, result, intent)
        if (request != EXPORT || result != RESULT_OK) return
        val uri = intent?.data?.takeIf { it.scheme == "content" } ?: return
        export.isEnabled = false
        thread {
            val saved =
                runCatching {
                        checkNotNull(contentResolver.openOutputStream(uri)).use {
                            journal.export(it)
                        }
                    }
                    .isSuccess
            runOnUiThread {
                if (isDestroyed) return@runOnUiThread
                export.isEnabled = true
                toast(if (saved) "Журнал сохранён." else "Ошибка сохранения. Выберите другой файл.")
            }
        }
    }

    private fun toast(text: String) = Toast.makeText(this, text, Toast.LENGTH_LONG).show()

    override fun onSaveInstanceState(out: Bundle) {
        out.putInt("filter", selected)
        super.onSaveInstanceState(out)
    }

    override fun onResume() {
        super.onResume()
        handler.post(refresh)
    }

    override fun onPause() {
        handler.removeCallbacks(refresh)
        super.onPause()
    }

    private inner class EventsAdapter : BaseAdapter() {
        var rows: List<LogRow> = emptyList()

        override fun getCount() = rows.size

        override fun getItem(position: Int) = rows[position]

        override fun getItemId(position: Int) = position.toLong()

        override fun getView(index: Int, view: View?, parent: ViewGroup): View {
            val holder = view?.tag as? EventView ?: EventView()
            holder.bind(rows[index])
            return holder.root
        }
    }

    private inner class EventView {
        val root =
            column().apply {
                setPadding(dp(4), dp(12), dp(4), dp(12))
                tag = this@EventView
            }
        val header = root.add(row())
        val badge = header.add(label("", 11, Text, true), dp(80), dp(23))
        val time = header.add(label("", 12, Hint), 0, left = 10, weight = 1f)
        val title = root.add(label("", 15, Text, true), top = 6)
        val description = root.add(label("", 13, Soft), top = 2)

        init {
            badge.gravity = Gravity.CENTER
            time.gravity = Gravity.END
            description.maxLines = 2
            description.ellipsize = TextUtils.TruncateAt.END
        }

        fun bind(record: LogRow) {
            val color = record.level.accent
            badge.background = shape((color and 0xffffff) or 0x21000000, 7, 0)
            badge.setTextColor(color)
            badge.text = record.level.name
            time.text = record.utc.substring(11, 23)
            title.text = record.title()
            description.text = record.detail()
        }
    }
}
