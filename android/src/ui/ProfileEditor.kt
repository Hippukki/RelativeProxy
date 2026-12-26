// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.text.InputType

/**
 * Открыть форму создания или изменения профиля.
 *
 * @param index Индекс записи или −1 для нового профиля.
 */
internal fun Main.editProfile(index: Int) {
    if (!editable()) return
    ProfileEditor(this, index).show()
}

/**
 * Черновик ручного подключения. Данные попадают в настройки после проверки всех полей.
 *
 * @property screen Владелец защищённого диалога.
 * @property index Изменяемая запись или −1 при создании.
 */
private class ProfileEditor(private val screen: Main, private val index: Int) {
    /** Исходные данные для заполнения полей. */
    private val profile = screen.data.profiles.getOrNull(index)

    /** Поля в порядке клавиатурной навигации. */
    private val fields = screen.column()

    /** Видимое название профиля. */
    private val name =
        fields.field("Название", "Рабочий профиль", profile?.name.orEmpty(), Profile.NAME_LIMIT)

    /** Для новых подключений по умолчанию выбран HTTPS. */
    private var tls = profile?.scheme != "http"

    init {
        addProtocolChoice()
    }

    /** Адрес без схемы. */
    private val host =
        fields.field("Адрес сервера", "proxy.example.com", profile?.host.orEmpty(), 253)

    /** Номер порта без знака и разделителей. */
    private val port =
        fields.field(
            "Порт",
            "8080",
            profile?.port?.toString().orEmpty(),
            5,
            InputType.TYPE_CLASS_NUMBER,
        )

    /** Имя пользователя без подсказок клавиатуры. */
    private val login =
        fields.field(
            "Логин",
            "Имя пользователя",
            profile?.username.orEmpty(),
            256,
            InputType.TYPE_CLASS_TEXT or
                InputType.TYPE_TEXT_VARIATION_PASSWORD or
                InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS,
        )

    /** Пароль без сохранения состояния компонента. */
    private val password =
        fields.field(
            "Пароль",
            "Пароль прокси",
            profile?.password.orEmpty(),
            768,
            InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD,
        )

    /** Объяснить последствия переключения схемы до сохранения. */
    private fun addProtocolChoice() =
        with(screen) {
            val help = label("", 13)
            /** Показать последствия выбранного протокола до ввода реквизитов. */
            fun showProtocolHint() {
                help.text =
                    if (tls) "Нужны TLS и действительный сертификат сервера."
                    else "HTTP передаёт логин и пароль прокси без шифрования."
                help.setTextColor(if (tls) Soft else Rose)
            }
            fields.segments(listOf("HTTP", "HTTPS"), if (tls) 1 else 0) { scheme ->
                tls = scheme == 1
                showProtocolHint()
            }
            fields.add(help, top = 8)
            showProtocolHint()
        }

    /** Проверить имя и сохранить профиль в текущей конфигурации. */
    fun show() =
        with(screen) {
            form(if (profile == null) "Новый профиль" else "Изменить профиль", fields) {
                val title = name.text.toString().trim()
                if (data.nameTaken(title, index)) throw DisplayIssue("Это название уже занято.")
                if (save(data.withProfile(index, readProfile(title)))) navigate(HOME_PAGE)
            }
        }

    /** Преобразовать ввод в профиль без включения реквизитов в сообщение об ошибке. */
    private fun readProfile(title: String): Profile =
        try {
            Profile(
                title,
                if (tls) "https" else "http",
                server(host.text.toString()),
                port.text.toString().toInt(),
                login.text.toString(),
                password.text.toString(),
            )
        } catch (_: Exception) {
            throw DisplayIssue(
                "Заполните все поля. Адрес без схемы, порт от 1 до 65535, логин без двоеточия."
            )
        }
}
