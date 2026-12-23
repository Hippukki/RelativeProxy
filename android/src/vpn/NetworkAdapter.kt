// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities as Cap
import android.system.OsConstants
import io.nekohasekai.libbox.Libbox
import io.nekohasekai.libbox.NetworkInterface
import java.net.NetworkInterface as Nic

/**
 * Снимок сетевого интерфейса Android для libbox.
 *
 * @property network Физическая сеть.
 * @property cap Возможности сети.
 * @property props Адреса и маршруты интерфейса.
 * @property nic Интерфейс операционной системы.
 */
internal class NetworkAdapter(
    val network: Network,
    private val cap: Cap,
    private val props: LinkProperties,
    val nic: Nic,
) {
    /** Признак тарифицируемого трафика. */
    val metered
        get() = !cap.hasCapability(Cap.NET_CAPABILITY_NOT_METERED)

    /**
     * Оценить пригодность сети для исходящих подключений.
     *
     * @param active Текущая активная сеть Android.
     * @return Приоритет с учётом доступности интернета, тарификации и Wi-Fi.
     */
    fun priority(active: Network?): Int =
        (if (cap.hasCapability(Cap.NET_CAPABILITY_VALIDATED)) 8 else 0) +
            (if (network == active) 4 else 0) +
            (if (!metered) 2 else 0) +
            (if (cap.hasTransport(Cap.TRANSPORT_WIFI)) 1 else 0)

    /**
     * Подготовить сведения об интерфейсе для ядра.
     *
     * @return Интерфейс с адресами, DNS, MTU и шлюзами.
     */
    fun toInterface(): NetworkInterface =
        NetworkInterface().apply {
            name = props.interfaceName
            index = nic.index
            setMTU(runCatching { nic.mtu }.getOrDefault(1500))
            flags = OsConstants.IFF_UP or OsConstants.IFF_RUNNING
            metered = this@NetworkAdapter.metered
            type =
                when {
                    cap.hasTransport(Cap.TRANSPORT_WIFI) -> Libbox.InterfaceTypeWIFI
                    cap.hasTransport(Cap.TRANSPORT_CELLULAR) -> Libbox.InterfaceTypeCellular
                    cap.hasTransport(Cap.TRANSPORT_ETHERNET) -> Libbox.InterfaceTypeEthernet
                    else -> Libbox.InterfaceTypeOther
                }
            addresses =
                Strings(
                    props.linkAddresses.map {
                        it.address.hostAddress!!.substringBefore('%') + "/" + it.prefixLength
                    }
                )
            setDNSServer(Strings(props.dnsServers.mapNotNull { it.hostAddress }))
            gateway =
                Strings(
                    props.routes.filter { it.isDefaultRoute }.mapNotNull { it.gateway?.hostAddress }
                )
        }
}
