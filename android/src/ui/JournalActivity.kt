// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.widget.*
import kotlin.concurrent.thread

/** Код запроса системного выбора файла. */
private const val EXPORT = 1

/** Экран просмотра и экспорта журнала подключений. */
class JournalActivity : Activity() {
    /** Планировщик обновлений интерфейса. */
    private val handler = Handler(Looper.getMainLooper())

    /** Адаптер событий выбранного уровня. */
    private val adapter = EventsAdapter()

    /** Кнопки выбора уровня с числом событий. */
    private val filters = mutableListOf<TextView>()

    /** Список записей журнала. */
    private lateinit var list: ListView

    /** Кнопка сохранения всех событий. */
    private lateinit var export: TextView

    /** Предупреждение о содержимом или сбое записи. */
    private lateinit var hint: TextView

    /** Индекс выбранного уровня. */
    private var selected = 0

    /** Одна команда выбора уровня для узкого экрана или крупного шрифта. */
    private var compactFilter: TextView? = null

    /** Уровни в том же порядке, что у пользовательских подписей. */
    private val levels = listOf(null, Severity.INFO, Severity.WARNING, Severity.ERROR)

    /** Последнее событие в отображённом снимке. */
    private var latest: LogRow? = null

    /** Подписи фильтров в порядке уровней. */
    private val labels = listOf("Все", "Инфо", "Внимание", "Ошибки")

    /** Периодическое обновление начала списка. */
    private val refresh =
        object : Runnable {
            /** Обновить начало списка без смещения при чтении старых событий. */
            override fun run() {
                if (list.firstVisiblePosition == 0) update(false)
                handler.postDelayed(this, 1200)
            }
        }

    /**
     * Построить экран и восстановить выбранный фильтр.
     *
     * @param state Сохранённое состояние экрана.
     */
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
        header.add(
            iconAction(R.drawable.ic_chev, "Назад") { finish() }.apply { rotation = 180f },
            dp(48),
            dp(48),
        )
        header.add(
            label(if (largeText) "Журнал" else "Журнал подключений", 20, Text, true),
            0,
            left = 5,
            weight = 1f,
        )
        body.add(label("До 300 последних событий  ·  Время в UTC", 13, Hint), top = 10)
        addFilters(body)
        addEventList(body)
        hint = body.add(label("", 13, Soft), top = 10)
        export =
            body.add(
                button("Сохранить журнал", true) { chooseFile() }.icon(R.drawable.ic_doc, Deep),
                top = 10,
            )
        setContentView(root)
        update(true)
    }

    /**
     * Создать кнопки уровней событий.
     *
     * @param body Контейнер журнала.
     */
    private fun addFilters(body: LinearLayout) {
        if (largeText) {
            compactFilter =
                body.add(
                    button("Уровень событий") { chooseLevel() }.icon(R.drawable.ic_settings, Mint),
                    top = 10,
                )
            return
        }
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
    }

    /** Сохранить доступ к счётчику каждого уровня без переноса названия внутри слова. */
    private fun chooseLevel() {
        val records = journal.entries()
        val options =
            labels.mapIndexed { index, text ->
                val count =
                    if (index == 0) records.size else records.count { it.level == levels[index] }
                "$text · $count"
            }
        secureDialog(
            AlertDialog.Builder(this).setTitle("Уровень событий").setItems(
                options.toTypedArray()
            ) { _, index ->
                selected = index
                update(true)
            }
        )
    }

    /**
     * Разместить список событий и пояснение для пустой выборки.
     *
     * @param body Контейнер журнала.
     */
    private fun addEventList(body: LinearLayout) {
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
    }

    /**
     * Обновить выборку и счётчики.
     *
     * @param force Перейти к началу списка после смены фильтра.
     */
    private fun update(force: Boolean) {
        hint.text =
            if (journal.failed) "Не все события записаны. Проверьте свободное место."
            else "Файл содержит домены и IP. Экспорт включает все уровни."
        val records = journal.entries()
        if (!force && latest == records.firstOrNull()) return
        latest = records.firstOrNull()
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
        compactFilter?.text = "Фильтр · " + labels[selected] + " · " + adapter.rows.size
        adapter.notifyDataSetChanged()
        if (force) list.setSelection(0)
    }

    /**
     * Показать все поля выбранного события.
     *
     * @param record Запись для подробного просмотра.
     */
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

    /** Открыть системный выбор документа для экспорта. */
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

    /**
     * Сохранить журнал в выбранный документ в фоновом потоке.
     *
     * @param request Код запроса.
     * @param result Результат выбора.
     * @param intent Данные выбранного документа.
     */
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

    /**
     * Сообщить результат экспорта.
     *
     * @param text Текст уведомления.
     */
    private fun toast(text: String) = Toast.makeText(this, text, Toast.LENGTH_LONG).show()

    /**
     * Сохранить номер активного фильтра.
     *
     * @param out Системный контейнер состояния.
     */
    override fun onSaveInstanceState(out: Bundle) {
        out.putInt("filter", selected)
        super.onSaveInstanceState(out)
    }

    /** Возобновить обновление списка событий. */
    override fun onResume() {
        super.onResume()
        handler.post(refresh)
    }

    /** Остановить таймер при скрытии экрана. */
    override fun onPause() {
        handler.removeCallbacks(refresh)
        super.onPause()
    }
}
