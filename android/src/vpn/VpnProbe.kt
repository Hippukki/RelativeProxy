// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.VpnService
import android.os.SystemClock
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.Socket
import java.net.URL
import java.util.Locale
import javax.net.ssl.HttpsURLConnection

/**
 * Измерить задержку TCP вне VPN.
 *
 * @param target Адрес прокси текущего сеанса.
 * @return Время подключения в миллисекундах или прочерк.
 */
internal fun VpnService.measureProxyLatency(target: InetSocketAddress?): String =
    runCatching {
            Socket().use { socket ->
                // Привязка создаёт дескриптор сокета до вызова protect().
                socket.bind(InetSocketAddress(0))
                check(protect(socket))
                val before = SystemClock.elapsedRealtime()
                socket.connect(target, 4000)
                (SystemClock.elapsedRealtime() - before).coerceAtLeast(1).toString() + " мс"
            }
        }
        .getOrDefault("—")

/**
 * Запросить внешний IP через активную сеть VPN.
 *
 * @param latency Подготовленная подпись задержки.
 * @return Состояние подключения с адресом и страной.
 */
internal fun VpnService.readExitStatus(latency: String): Status {
    val connectivity = getSystemService(ConnectivityManager::class.java)
    val network = connectivity.activeNetwork ?: error("offline")
    require(
        connectivity
            .getNetworkCapabilities(network)
            ?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true
    )
    val connection =
        network.openConnection(URL("https://$RESOLVER/cdn-cgi/trace"), Proxy.NO_PROXY)
            as HttpsURLConnection
    val fields =
        try {
            connection.connectTimeout = 6000
            connection.readTimeout = 6000
            connection.useCaches = false
            connection.instanceFollowRedirects = false
            require(connection.responseCode == 200)
            connection.inputStream.bufferedReader().use { reader ->
                reader.lineSequence().take(48).associate {
                    it.substringBefore('=') to it.substringAfter('=')
                }
            }
        } finally {
            connection.disconnect()
        }
    val ip = fields["ip"] ?: error("ip")
    require(ip.matches(Regex("[a-fA-F0-9:.]{1,45}")) && legalIp(InetAddress.getByName(ip)))
    val countryCode = fields["loc"]?.takeIf { it.matches(Regex("[A-Z]{2}")) }.orEmpty()
    val country = Locale("", countryCode).getDisplayCountry(Locale("ru")).ifBlank { "—" }
    return Status(true, "Подключено", ip, country, latency)
}
