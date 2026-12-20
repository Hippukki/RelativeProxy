package app.relativeproxy

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Typeface
import android.net.VpnService
import android.os.*
import android.provider.Settings
import android.service.quicksettings.TileService
import android.text.InputFilter
import android.text.InputType
import android.view.*
import android.widget.*
import java.util.Locale
import kotlin.concurrent.thread

class Main : Activity() {
    private var data = BundleV1()
    private val plan
        get() = data.rules ?: Rules()

    private var page = 0
    private var badVault = false
    private var last = Status()
    private var counter: TextView? = null
    private var pending: PairClient? = null
    private val h = Handler(Looper.getMainLooper())
    private val installed by lazy {
        packageManager
            .queryIntentActivities(
                Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER),
                0,
            )
            .filter { it.activityInfo.packageName != packageName }
            .associate { it.activityInfo.packageName to it.loadLabel(packageManager).toString() }
    }
    private val tick =
        object : Runnable {
            override fun run() {
                val s = Tunnel.state
                if (last != s) {
                    last = s
                    render()
                }
                val m = Tunnel.meter
                if (m != null) counter?.text = "↓  " + size(m.down) + "      ↑  " + size(m.up)
                h.postDelayed(this, 800)
            }
        }

    private fun size(n: Long): String {
        val scale = if (n >= 1048576) 1048576 else 1024
        return String.format(
            Locale("ru"),
            "%.1f %s",
            n.toDouble() / scale,
            if (scale == 1024) "КБ" else "МБ",
        )
    }

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        page = state?.getInt("page") ?: 0
        try {
            data = Vault.load(this)
        } catch (e: Exception) {
            badVault = true
        }
        render()
    }

    override fun onSaveInstanceState(out: Bundle) {
        out.putInt("page", page)
        super.onSaveInstanceState(out)
    }

    override fun onResume() {
        super.onResume()
        h.post(tick)
    }

    override fun onPause() {
        h.removeCallbacks(tick)
        super.onPause()
    }

    override fun onDestroy() {
        pending?.close()
        pending = null
        super.onDestroy()
    }

    override fun onBackPressed() {
        if (page != 0) go(0) else super.onBackPressed()
    }

    private fun go(n: Int) {
        page = n
        render()
    }

    private fun say(text: String) = Toast.makeText(this, text, Toast.LENGTH_LONG).show()

    private fun confirm(
        title: String,
        message: String,
        action: String = "Продолжить",
        yes: () -> Unit,
    ) {
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle(title)
                .setMessage(message)
                .setNegativeButton("Отмена", null)
                .setPositiveButton(action) { _, _ -> yes() }
        )
    }

    private fun save(value: BundleV1): Boolean {
        if (Tunnel.state.running || badVault) {
            say("Для изменения настроек отключите VPN.")
            return false
        }
        try {
            Vault.save(this, value)
        } catch (e: Exception) {
            say("Не удалось сохранить данные в защищённом хранилище.")
            return false
        }
        data = value
        render()
        return true
    }

    private fun LinearLayout.item(
        title: String,
        sub: String,
        accent: Boolean = false,
        click: () -> Unit,
    ) {
        val r = add(row(), top = 10)
        r.setPadding(dp(16), dp(13), dp(16), dp(13))
        pressable(
            r,
            if (accent) Selected else Panel,
            if (accent) 0xff28685f.toInt() else Border,
            click,
        )
        val v = r.add(column(), 0, weight = 1f)
        v.add(label(title, 16, if (accent) Mint else Text, true))
        if (sub.isNotEmpty()) v.add(label(sub, 13, Soft), top = 3)
        r.add(label("›", 25, if (accent) Mint else Hint), Auto, left = 12)
    }

    private fun LinearLayout.section(s: String) {
        add(label(s, 18, Text, true), top = 21)
    }

    private fun LinearLayout.note(s: String) {
        add(label(s, 13, Hint), top = 10)
    }

    private fun render() {
        val root = FrameLayout(this)
        insets(root)
        val scroll = ScrollView(this).apply { isVerticalScrollBarEnabled = false }
        root.addView(
            scroll,
            FrameLayout.LayoutParams(
                minOf(resources.displayMetrics.widthPixels, dp(600)),
                Full,
                Gravity.CENTER_HORIZONTAL,
            ),
        )
        val body = column()
        body.setPadding(dp(19), dp(14), dp(19), dp(32))
        scroll.addView(body)
        val header = body.add(row())
        if (page == 0) {
            header.add(ImageView(this).apply { setImageResource(R.drawable.mark) }, dp(32), dp(32))
            header.add(label("Relative Proxy", 21, Text, true), 0, left = 10, weight = 1f)
            header.add(
                button("•••", false, Mint) { options() }
                    .apply { contentDescription = "Настройки и справка" },
                dp(48),
            )
        } else {
            header.add(button("‹") { go(0) }.apply { contentDescription = "Назад" }, dp(48))
            header.add(
                label(if (page == 1) "Профили" else "Маршруты", 23, Text, true),
                0,
                left = 14,
                weight = 1f,
            )
        }
        counter = null
        if (badVault) {
            body.section("Хранилище недоступно")
            body.note(
                "Не удалось расшифровать профили. После сброса можно добавить их вручную или перенести с компьютера."
            )
            body.add(
                button("Сбросить данные", false, Rose) {
                    confirm(
                        "Сбросить хранилище?",
                        "Все локальные профили и правила будут удалены.",
                        "Сбросить",
                    ) {
                        Vault.reset(this)
                        badVault = false
                        go(0)
                    }
                },
                top = 15,
            )
        } else
            when (page) {
                1 -> body.profiles()
                2 -> body.routes()
                else -> body.home()
            }
        setContentView(root)
    }

    private fun LinearLayout.home() {
        val s = Tunnel.state
        val p = data.profiles.getOrNull(data.active)
        val hero = add(FrameLayout(this@Main), top = 17)
        hero.addView(Orbit(this@Main), FrameLayout.LayoutParams(Full, Full))
        val box = column()
        box.setPadding(dp(18), dp(18), dp(16), dp(19))
        hero.addView(box)
        box.add(label("●   РЕЖИМ  VPN", 12, if (s.running) Mint else Soft, true))
        box.add(label(s.title, 25, Text, true), top = 7)
        box.add(
            label(
                if (s.running) "Выход через прокси"
                else if (p == null) "Добавьте профиль\nили сканируйте QR-код."
                else "Обычное подключение\nк интернету",
                14,
                Soft,
            ),
            top = 8,
        )
        if (s.detail.isNotEmpty()) add(label(s.detail, 14, Rose), top = 12)
        val metrics = add(column(), top = 12)
        metrics.setPadding(dp(16), dp(11), dp(16), dp(12))
        metrics.background = shape()
        val r = metrics.add(row())
        fun metric(title: String, value: String, weight: Float) {
            val b = r.add(column(), 0, weight = weight)
            b.add(label(title, 12, Hint))
            b.add(label(value, 14, Text, true), top = 4)
        }
        metric("Внешний IP", s.ip, 1.42f)
        metric("Страна", s.country, 1.15f)
        metric("Пинг", s.delay, .72f)
        if (s.running) counter = metrics.add(label("↓  —       ↑  —", 13, Mint, true), top = 7)
        if (p != null) {
            item(p.name, p.scheme.uppercase() + "   ·   " + p.host + ":" + p.port, true) { go(1) }
            add(
                button(if (s.running) "Отключить" else "Подключить", true) {
                    if (s.running) Tunnel.toggle(this@Main) else begin()
                },
                top = 14,
            )
            section("Управление")
            item("Профили", "Сохранено  ·  " + data.profiles.size) { go(1) }
        } else {
            section("Первое подключение")
            add(button("Сканировать QR", true) { scan() }, top = 12)
            add(button("Добавить вручную") { edit(-1) }, top = 10)
        }
        val unresolved = plan.items.count { it.kind == "windows" }
        item(
            "Маршруты",
            (if (plan.defaultProxy) "Через прокси" else "Напрямую") +
                " по умолчанию  ·  " +
                plan.items.size +
                if (unresolved > 0) "\nБез приложения  ·  " + unresolved else "",
        ) {
            go(2)
        }
        if (p != null) item("Сканировать QR", "Получить профили и правила с ПК") { scan() }
        if (p == null)
            note(
                "Для переноса по Wi-Fi откройте в Desktop «Профили прокси» → «Связать устройство». Телефон и ПК должны быть в одной сети."
            )
        if (s.running) note("Профили и маршруты можно изменить после отключения VPN.")
    }

    private fun options() {
        val items =
            arrayOf(
                "Блокировка при обрыве",
                "Плитка быстрых настроек",
                "Подключение и данные",
                "О приложении",
            )
        secureDialog(
            AlertDialog.Builder(this).setTitle("Настройки").setItems(items) { _, index ->
                when (index) {
                    0 ->
                        confirm(
                            "Блокировка при обрыве",
                            "В настройках VPN выберите Relative Proxy. Включите постоянную работу VPN и блокировку соединений без VPN. Блокировка может помешать импорту с ПК при отключённом VPN.",
                            "Открыть настройки",
                        ) {
                            runCatching { startActivity(Intent(Settings.ACTION_VPN_SETTINGS)) }
                                .onFailure { say("Откройте настройки VPN в Android.") }
                        }
                    1 ->
                        if (Build.VERSION.SDK_INT >= 33) {
                            getSystemService(android.app.StatusBarManager::class.java)
                                .requestAddTileService(
                                    android.content.ComponentName(this, Quick::class.java),
                                    "Relative Proxy",
                                    android.graphics.drawable.Icon.createWithResource(
                                        this,
                                        R.drawable.mark,
                                    ),
                                    mainExecutor,
                                ) {}
                        } else
                            say(
                                "Откройте панель быстрых настроек и добавьте плитку Relative Proxy."
                            )
                    2 ->
                        info(
                            "Подключение и данные",
                            "Прокси передаёт TCP через CONNECT. UDP на этом маршруте заблокирован. Прямые подключения используют IP вашей сети. Системные DNS-запросы идут через прокси к Cloudflare по HTTPS.\n\nРаз в минуту приложение проверяет IP и страну выхода через 1.1.1.1. Пинг показывает время TCP-подключения к прокси. Счётчики учитывают весь туннель.\n\nПрофили шифруются ключом из Android Keystore. Список приложений обрабатывается на телефоне.",
                        )
                    else ->
                        info(
                            "Relative Proxy 0.1.1",
                            "Клиент HTTP- и HTTPS-прокси для Android 10 и новее. Настраивайте маршруты для приложений и сайтов или переносите профили с ПК по QR-коду.\n\nСетевой модуль — sing-box 1.14.10 (GPLv3+).\nСканер QR-кодов — ZXing (Apache 2.0).\n\nЛицензии доступны в архиве исходного кода.",
                        )
                }
            }
        )
    }

    private fun info(title: String, s: String) {
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle(title)
                .setMessage(s)
                .setPositiveButton("Понятно", null)
        )
    }

    private fun editable(): Boolean {
        if (!Tunnel.state.running) return true
        say("Сначала отключите VPN.")
        return false
    }

    private fun LinearLayout.profiles() {
        note("Выберите профиль для подключения или редактирования.")
        for ((i, p) in data.profiles.withIndex()) {
            item(
                (if (i == data.active) "✓   " else "") + p.name,
                p.scheme.uppercase() + "  ·  " + p.host + ":" + p.port,
                i == data.active,
            ) {
                if (editable())
                    secureDialog(
                        AlertDialog.Builder(this@Main).setTitle(p.name).setItems(
                            arrayOf("Выбрать", "Изменить", "Удалить")
                        ) { _, n ->
                            when (n) {
                                0 -> if (save(data.copy(active = i))) go(0)
                                1 -> edit(i)
                                else ->
                                    confirm("Удалить профиль?", p.name, "Удалить") {
                                        val a =
                                            when {
                                                data.active > i -> data.active - 1
                                                data.active == i -> 0
                                                else -> data.active
                                            }
                                        save(
                                            data.copy(
                                                profiles =
                                                    data.profiles.filterIndexed { j, _ -> j != i },
                                                active = a,
                                            )
                                        )
                                    }
                            }
                        }
                    )
            }
        }
        add(button("Новый профиль", true) { edit(-1) }, top = 18)
        add(button("Сканировать QR") { scan() }, top = 10)
    }

    private fun LinearLayout.field(
        title: String,
        hint: String,
        value: String,
        max: Int,
        mode: Int = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS,
    ): EditText {
        add(label(title, 13, Soft), top = 10)
        return add(
            EditText(this@Main).apply {
                setSingleLine(true)
                inputType = mode
                setText(value)
                setTextColor(Text)
                setHintTextColor(Hint)
                this.hint = hint
                textSize = 16f
                background = shape(Ink, 11)
                isSaveEnabled = false
                importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
                filters = arrayOf(InputFilter.LengthFilter(max))
                setPadding(dp(13), dp(12), dp(13), dp(12))
            },
            top = 5,
        )
    }

    private fun form(
        title: String,
        body: LinearLayout,
        saveText: String = "Сохранить",
        submit: () -> Unit,
    ) {
        body.setPadding(dp(20), dp(6), dp(20), dp(8))
        val err = body.add(label("", 14, Rose), top = 6)
        val d =
            secureDialog(
                AlertDialog.Builder(this)
                    .setTitle(title)
                    .setView(ScrollView(this).apply { addView(body) })
                    .setNegativeButton("Отмена", null)
                    .setPositiveButton(saveText, null)
            )
        d.getButton(-1).setOnClickListener {
            try {
                submit()
                d.dismiss()
            } catch (e: Exception) {
                err.text = if (e is DisplayIssue) e.message else "Проверьте значения и длину полей."
                err.post {
                    err.requestRectangleOnScreen(android.graphics.Rect(0, 0, err.width, err.height))
                }
            }
        }
    }

    private class DisplayIssue(message: String) : Exception(message)

    private fun edit(index: Int) {
        if (!editable()) return
        val p = data.profiles.getOrNull(index)
        val b = column()
        val name = b.field("Название", "Рабочий профиль", p?.name.orEmpty(), 28)
        val tls =
            b.add(
                Switch(this).apply {
                    text = "HTTPS"
                    isChecked = p?.scheme != "http"
                    minHeight = dp(49)
                    setTextColor(Text)
                },
                top = 6,
            )
        val help = b.add(label("", 13))
        fun scheme() {
            help.text =
                if (tls.isChecked)
                    "Сервер должен поддерживать TLS и иметь действительный сертификат."
                else "HTTP передаёт логин и пароль прокси без шифрования."
            help.setTextColor(if (tls.isChecked) Soft else Rose)
        }
        scheme()
        tls.setOnCheckedChangeListener { _, _ -> scheme() }
        val host = b.field("Адрес сервера", "proxy.example.com", p?.host.orEmpty(), 253)
        val port =
            b.field("Порт", "8080", p?.port?.toString().orEmpty(), 5, InputType.TYPE_CLASS_NUMBER)
        val login = b.field("Логин", "Имя пользователя", p?.username.orEmpty(), 256)
        val pass =
            b.field(
                "Пароль",
                "Пароль прокси",
                p?.password.orEmpty(),
                768,
                InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD,
            )
        form(if (p == null) "Новый профиль" else "Изменить профиль", b) {
            val title = name.text.toString().trim()
            if (
                data.profiles
                    .filterIndexed { i, _ -> i != index }
                    .any { it.name.equals(title, true) }
            )
                throw DisplayIssue("Это название уже занято.")
            val value =
                try {
                    Profile(
                        title,
                        if (tls.isChecked) "https" else "http",
                        server(host.text.toString()),
                        port.text.toString().toInt(),
                        login.text.toString(),
                        pass.text.toString(),
                    )
                } catch (e: Exception) {
                    throw DisplayIssue(
                        "Заполните все поля. Адрес без схемы, порт от 1 до 65535, логин без двоеточия."
                    )
                }
            val ps = data.profiles.toMutableList()
            if (index < 0) ps.add(value) else ps[index] = value
            if (save(data.copy(profiles = ps, active = ps.indexOf(value)))) go(0)
        }
    }

    private fun LinearLayout.routes() {
        note(
            "Приоритет у самого точного домена, затем у приложения. Для остальных соединений действует маршрут по умолчанию."
        )
        item("По умолчанию", if (plan.defaultProxy) "Через прокси" else "Напрямую", true) {
            if (editable())
                secureDialog(
                    AlertDialog.Builder(this@Main).setTitle("Остальной трафик").setItems(
                        arrayOf("Через прокси", "Напрямую")
                    ) { _, i ->
                        save(data.copy(rules = plan.copy(defaultProxy = i == 0)))
                    }
                )
        }
        for (proxy in listOf(true, false)) {
            section(if (proxy) "Через прокси" else "Напрямую")
            val r = add(row(), top = 9)
            r.add(
                button("+  Сайт", false, Mint) { if (editable()) addDomain(proxy) },
                0,
                weight = 1f,
            )
            r.add(
                button("+  Приложение", false, Mint) { if (editable()) pick(proxy, null) },
                0,
                left = 8,
                weight = 1.2f,
            )
            for (entry in plan.items.filter { it.proxy == proxy }) {
                val title = installed[entry.name] ?: entry.name
                val sub =
                    when (entry.kind) {
                        "domain" -> "Домен и поддомены"
                        "windows" -> "Выберите приложение Android"
                        else -> entry.name
                    }
                item(title, sub) {
                    if (editable()) {
                        val list =
                            mutableListOf(
                                if (proxy) "Перенести в «Напрямую»"
                                else "Перенести в «Через прокси»",
                                "Удалить",
                            )
                        if (entry.kind != "domain") list.add("Выбрать приложение")
                        secureDialog(
                            AlertDialog.Builder(this@Main).setTitle(title).setItems(
                                list.toTypedArray()
                            ) { _, n ->
                                when (n) {
                                    0 -> change(entry.copy(proxy = !proxy))
                                    1 ->
                                        save(
                                            data.copy(rules = plan.copy(items = plan.items - entry))
                                        )
                                    else -> pick(proxy, entry)
                                }
                            }
                        )
                    }
                }
            }
        }
        note(
            "Нажмите на правило, чтобы изменить маршрут. Если домен неизвестен, применяется правило приложения. Если приложение определить не удалось, а для части приложений задан прокси, соединение без доменного правила пойдёт через прокси."
        )
    }

    private fun change(r: Rule, previous: Rule? = null) {
        val base = if (previous == null) plan else plan.copy(items = plan.items - previous)
        try {
            val next = data.copy(rules = base.put(r))
            if (base.items.any { it.name == r.name && it.kind == r.kind && it.proxy != r.proxy })
                confirm("Изменить маршрут?", r.name, "Перенести") { save(next) }
            else save(next)
        } catch (e: Exception) {
            say("Можно сохранить до 128 правил.")
        }
    }

    private fun addDomain(proxy: Boolean) {
        val b = column()
        val field = b.field("Домен или ссылка", "example.org", "", 2048)
        form(if (proxy) "Через прокси" else "Напрямую", b, "Добавить") {
            val d =
                try {
                    domain(field.text.toString())
                } catch (e: Exception) {
                    throw DisplayIssue("Нужен домен сайта, например example.org.")
                }
            change(Rule("domain", d, proxy))
        }
    }

    private fun pick(proxy: Boolean, previous: Rule?) {
        val list = installed.entries.sortedBy { it.value.lowercase() }
        secureDialog(
            AlertDialog.Builder(this)
                .setTitle(previous?.name ?: "Приложение Android")
                .setItems(list.map { it.value + "\n" + it.key }.toTypedArray()) { _, n ->
                    try {
                        change(Rule("android", list[n].key, proxy), previous)
                    } catch (e: Exception) {
                        say("Пакет недоступен.")
                    }
                }
                .setNegativeButton("Отмена", null)
        )
    }

    private fun begin() {
        val p = data.profiles.getOrNull(data.active) ?: return
        val unresolved = plan.items.count { it.kind == "windows" }
        val text =
            "Android создаст локальный VPN. TCP-соединения пойдут по заданным маршрутам. На маршруте через прокси UDP заблокирован. Для проверки IP и системного DNS приложение обращается к Cloudflare через прокси." +
                (if (p.scheme == "http") "\n\nHTTP передаёт логин и пароль прокси без шифрования."
                else "") +
                (if (unresolved > 0)
                    "\n\nНеактивных правил Windows — " +
                        unresolved +
                        ". Назначьте приложения в «Маршрутах»."
                else "")
        confirm("Подключить «" + p.name + "»?", text, "Подключить") {
            if (
                Build.VERSION.SDK_INT >= 33 &&
                    checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) !=
                        PackageManager.PERMISSION_GRANTED
            )
                requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 4)
            else prepareVpn()
        }
    }

    private fun prepareVpn() {
        val i = VpnService.prepare(this)
        if (i == null) {
            if (!Tunnel.state.running) Tunnel.toggle(this)
        } else startActivityForResult(i, 1)
    }

    private fun scan() {
        if (!editable()) return
        if (checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(arrayOf(Manifest.permission.CAMERA), 2)
        else startActivityForResult(Intent(this, Scanner::class.java), 3)
    }

    override fun onRequestPermissionsResult(
        code: Int,
        permissions: Array<out String>,
        results: IntArray,
    ) {
        super.onRequestPermissionsResult(code, permissions, results)
        if (code == 4) prepareVpn()
        else if (code == 2 && results.firstOrNull() == PackageManager.PERMISSION_GRANTED) scan()
        else say("Камера нужна только для сканирования QR.")
    }

    override fun onActivityResult(request: Int, result: Int, intent: Intent?) {
        super.onActivityResult(request, result, intent)
        if (result != RESULT_OK) return
        if (request == 1 && !Tunnel.state.running) Tunnel.toggle(this)
        if (request == 3) intent?.getStringExtra("qr")?.let(::receive)
    }

    private fun receive(qr: String) {
        val client = PairClient()
        pending = client
        val d =
            secureDialog(
                AlertDialog.Builder(this)
                    .setTitle("Связь с Desktop")
                    .setMessage("Проверяем QR-код и связь с ПК…")
                    .setNegativeButton("Отмена") { _, _ ->
                        pending = null
                        client.close()
                    }
                    .setOnCancelListener {
                        pending = null
                        client.close()
                    }
            )
        thread {
            val payload =
                runCatching {
                        client.use {
                            it.receive(qr) { code ->
                                runOnUiThread {
                                    if (pending === client && !isDestroyed) {
                                        d.setTitle("Код   " + code.chunked(3).joinToString("  "))
                                        d.setMessage(
                                            "Сверьте код на экранах телефона и ПК. Подтвердите передачу на ПК, только если все шесть цифр совпадают."
                                        )
                                    }
                                }
                            }
                        }
                    }
                    .getOrNull()
            runOnUiThread {
                if (pending !== client || isDestroyed) return@runOnUiThread
                pending = null
                d.dismiss()
                if (payload == null)
                    info(
                        "Передача прервана",
                        "Проверьте время на обоих устройствах и подключение к одной сети. Убедитесь, что Desktop доступен в частной сети, и создайте новый QR-код.",
                    )
                else review(payload)
            }
        }
    }

    private fun review(incoming: BundleV1) {
        val adjusted = incoming.copy(rules = incoming.rules?.mapped(installed.keys))
        val merged =
            try {
                data.merge(adjusted)
            } catch (e: Exception) {
                say("После импорта будет превышен лимит в 64 профиля.")
                return
            }
        val lines =
            mutableListOf("Новых профилей  ·  " + (merged.profiles.size - data.profiles.size))
        for (p in merged.profiles.drop(data.profiles.size)) lines +=
            p.name + "  ·  " + p.scheme.uppercase() + "  " + p.host + ":" + p.port
        adjusted.rules?.let { rules ->
            lines += "\nТекущие правила будут заменены."
            lines += "По умолчанию " + if (rules.defaultProxy) "через прокси" else "напрямую"
            for (r in rules.items) lines +=
                (if (r.proxy) "Прокси  ·  " else "Прямо  ·  ") +
                    (installed[r.name] ?: r.name) +
                    if (r.kind == "windows") "  (неактивно)" else ""
            if (rules.items.any { it.kind == "windows" })
                lines += "\nДля неактивных правил выберите приложение в «Маршрутах»."
        }
        confirm("Импорт с ПК", lines.joinToString("\n"), "Сохранить") {
            if (save(merged)) {
                go(0)
                say("Импорт завершён.")
            }
        }
    }
}
