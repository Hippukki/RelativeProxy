// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/** Сведения об одном соединении и признаки учтённых ошибок. */
internal class NetworkFlow {
    /** Путь подключения. */
    var route: String? = null

    /** Транспортный протокол. */
    var network: String? = null

    /** Адрес входящего соединения. */
    var inbound: String? = null

    /** Проверенная конечная точка назначения. */
    var target: String? = null

    /** Имя узла из запроса DNS. */
    var domain: String? = null

    /** Тип записи DNS. */
    var query: String? = null

    /** Соединение уже учтено в числе проблемных. */
    var hasIssue = false

    /** Ошибка HTTP учтена в статистике. */
    var httpError = false

    /** Превышение времени ожидания учтено в статистике. */
    var timeout = false

    /** Ошибка открытия соединения учтена в статистике. */
    var openError = false

    /** Сбой передачи учтён в статистике. */
    var streamError = false
}
