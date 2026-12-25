// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Один объект маршрутизации, включая неподобранную на телефоне программу Windows.
 *
 * @property kind Тип объекта, включая платформу приложения.
 * @property name Нормализованный домен, имя приложения или ключ сервиса.
 */
internal data class RouteMember(val kind: String, val name: String) {
    init {
        if (kind == "service") checkId(name) else Rule(kind, name, false)
    }

    /** Ключ сравнения, разделяющий пакеты Android и одноимённые домены. */
    val key
        get() = "$kind/$name"

    /** Сохранить имя с типом объекта. */
    fun json() = obj("kind" to kind, "name" to name)
}
