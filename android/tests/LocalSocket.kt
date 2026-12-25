// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.net.InetSocketAddress
import java.net.Socket
import java.net.SocketAddress

/** Тестовый сокет обмена с Desktop на локальном компьютере. */
internal class LocalSocket : Socket() {
    /**
     * Перенаправить тестовый адрес эмулятора на локальный порт.
     *
     * @param endpoint Адрес из приглашения.
     * @param timeout Время ожидания в миллисекундах.
     */
    override fun connect(endpoint: SocketAddress, timeout: Int) {
        require((endpoint as InetSocketAddress).address.hostAddress == "10.0.2.2")
        super.connect(InetSocketAddress("127.0.0.1", endpoint.port), timeout)
    }
}
