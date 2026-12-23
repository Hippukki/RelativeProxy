// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.text.InputType
import android.widget.Switch

/**
 * Открыть форму создания или изменения профиля.
 *
 * @param index Индекс записи или −1 для нового профиля.
 */
internal fun Main.editProfile(index: Int) {
    if (!editable()) return
    val profile = data.profiles.getOrNull(index)
    val fields = column()
    val name =
        fields.field("Название", "Рабочий профиль", profile?.name.orEmpty(), Profile.NAME_LIMIT)
    val tls =
        fields.add(
            Switch(this).apply {
                text = "HTTPS"
                isChecked = profile?.scheme != "http"
                minHeight = dp(49)
                setTextColor(Text)
            },
            top = 6,
        )
    val help = fields.add(label("", 13))

    /** Обновить пояснение при переключении HTTPS. */
    fun showProtocolHint() {
        help.text =
            if (tls.isChecked) "Сервер должен поддерживать TLS и иметь действительный сертификат."
            else "HTTP передаёт логин и пароль прокси без шифрования."
        help.setTextColor(if (tls.isChecked) Soft else Rose)
    }
    showProtocolHint()
    tls.setOnCheckedChangeListener { _, _ -> showProtocolHint() }
    val host = fields.field("Адрес сервера", "proxy.example.com", profile?.host.orEmpty(), 253)
    val port =
        fields.field(
            "Порт",
            "8080",
            profile?.port?.toString().orEmpty(),
            5,
            InputType.TYPE_CLASS_NUMBER,
        )
    val login = fields.field("Логин", "Имя пользователя", profile?.username.orEmpty(), 256)
    val password =
        fields.field(
            "Пароль",
            "Пароль прокси",
            profile?.password.orEmpty(),
            768,
            InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD,
        )
    form(if (profile == null) "Новый профиль" else "Изменить профиль", fields) {
        val title = name.text.toString().trim()
        if (data.nameTaken(title, index)) throw DisplayIssue("Это название уже занято.")
        val value =
            try {
                Profile(
                    title,
                    if (tls.isChecked) "https" else "http",
                    server(host.text.toString()),
                    port.text.toString().toInt(),
                    login.text.toString(),
                    password.text.toString(),
                )
            } catch (e: Exception) {
                throw DisplayIssue(
                    "Заполните все поля. Адрес без схемы, порт от 1 до 65535, логин без двоеточия."
                )
            }
        if (save(data.withProfile(index, value))) navigate(HOME_PAGE)
    }
}
