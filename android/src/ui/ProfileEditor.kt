// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp

/** Добавление через подписку, ручной прокси или защищённую одноразовую передачу. */
internal suspend fun Client.addConnection() {
    requireIdle()
    sheets.show("Добавить подключение", "Закрыть") {
        CardGroup(background = Field) {
            Entry("По ссылке подписки", "Список серверов поставщика", R.drawable.ic_link, Sky) {
                sheets.dismiss()
                launch { subscription() }
            }
            DividerLine()
            Entry("Прокси вручную", "HTTP или HTTPS", R.drawable.ic_box, Amber) {
                sheets.dismiss()
                launch { editProfile() }
            }
            DividerLine()
            Entry("Сканировать QR с ПК", "Профили и правила", R.drawable.ic_qr) {
                sheets.dismiss()
                system(DeviceAction.Scan)
            }
        }
    }
}

/** Поля авторизации хранятся только в черновике защищённой панели. */
internal suspend fun Client.editProfile(record: ConnectionRecord? = null): Boolean {
    requireIdle()
    val before = data
    val index = if (record == null) -1 else before.manual.indexOfFirst { it.id == record.id }
    if (record != null && index < 0) throw DisplayIssue("Профиль больше недоступен.")
    if (index < 0 && before.manual.size >= BundleV1.PROFILE_LIMIT)
        throw DisplayIssue("Нет места для нового профиля.")
    val profile = before.profiles.getOrNull(index)
    var name by mutableStateOf(profile?.name.orEmpty())
    var tls by mutableStateOf(profile?.scheme != "http")
    var host by mutableStateOf(profile?.host.orEmpty())
    var port by mutableStateOf(profile?.port?.toString().orEmpty())
    var login by mutableStateOf(profile?.username.orEmpty())
    var password by mutableStateOf(profile?.password.orEmpty())
    val changed =
        sheets.show(
            if (profile == null) "Новый профиль" else "Изменить профиль",
            "Сохранить",
            cancel = true,
            secure = true,
            commit = {
                val title = name.trim()
                if (before.nameTaken(title, index)) throw DisplayIssue("Это название уже занято.")
                val value =
                    try {
                        Profile(
                            title,
                            if (tls) "https" else "http",
                            server(host),
                            port.toInt(),
                            login,
                            password,
                        )
                    } catch (_: Exception) {
                        throw DisplayIssue(
                            "Заполните все поля. Адрес без схемы, порт от 1 до 65535, логин без двоеточия."
                        )
                    }
                save(before.withProfile(index, value))
                true
            },
        ) {
            if (profile == null) Caption("После сохранения назначьте прокси в разделе «Маршруты».")
            Input("Название", name, "Рабочий профиль", limit = Profile.NAME_LIMIT) { name = it }
            Segments(listOf("HTTP", "HTTPS"), if (tls) 1 else 0) { tls = it == 1 }
            if (tls) Caption("Нужны TLS и действительный сертификат сервера.")
            else Notice("HTTP передаёт логин и пароль прокси без шифрования.", Rose)
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Box(Modifier.weight(1f)) {
                    Input(
                        "Адрес сервера",
                        host,
                        "proxy.example.com",
                        limit = 253,
                        type = KeyboardType.Uri,
                    ) {
                        host = it
                    }
                }
                Box(Modifier.width(100.dp)) {
                    Input("Порт", port, "8080", limit = 5, type = KeyboardType.Number) { port = it }
                }
            }
            Input("Логин", login, "Имя пользователя", secret = true, limit = 256) { login = it }
            Input(
                "Пароль",
                password,
                "Пароль прокси",
                secret = true,
                limit = 768,
                revealable = true,
            ) {
                password = it
            }
        }
    password = ""
    login = ""
    if (changed) go(Section.Profiles)
    return changed
}
