// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Профиль подключения к прокси.
 *
 * @property name Название в списке.
 * @property scheme Протокол подключения.
 * @property host Нормализованное имя или IP-адрес.
 * @property port TCP-порт сервера.
 * @property username Логин прокси.
 * @property password Пароль прокси.
 */
data class Profile(
    val name: String,
    val scheme: String,
    val host: String,
    val port: Int,
    val username: String,
    val password: String,
) {
    companion object {
        /** Предельная длина названия профиля. */
        const val NAME_LIMIT = 28
    }

    init {
        require(name.isNotBlank() && name.length <= NAME_LIMIT && isSafeText(name))
        require(scheme == "https" || scheme == "http")
        require(host == server(host) && port in 1..65535)
        require(
            username.isNotBlank() &&
                username.length <= 256 &&
                ':' !in username &&
                username.none(Char::isISOControl)
        )
        require(password.length in 1..768 && password.none(Char::isISOControl))
    }

    /**
     * Подготовить профиль для защищённого хранения.
     *
     * @return Объект JSON с данными входа.
     */
    fun json() =
        obj(
            "name" to name,
            "scheme" to scheme,
            "host" to host,
            "port" to port,
            "username" to username,
            "password" to password,
        )

    /**
     * Получить подпись профиля.
     *
     * @return Только название без данных входа.
     */
    override fun toString() = name
}
