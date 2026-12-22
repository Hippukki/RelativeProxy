package app.relativeproxy

import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities as Cap
import android.net.NetworkRequest
import android.system.OsConstants
import io.nekohasekai.libbox.*
import java.net.InetSocketAddress
import java.net.NetworkInterface as Nic

private class Strings(private val items: List<String>) : StringIterator {
    private val values = items.iterator()

    override fun next() = values.next()

    override fun hasNext() = values.hasNext()

    override fun len() = items.size
}

internal class Platform(private val vpn: Tunnel) : PlatformInterface, CommandServerHandler {
    private val cm = vpn.getSystemService(ConnectivityManager::class.java)
    private var callback: ConnectivityManager.NetworkCallback? = null
    private var observer: InterfaceUpdateListener? = null
    @Volatile private var network: Network? = null

    override fun openTun(options: TunOptions) = vpn.openInterface()

    override fun usePlatformAutoDetectInterfaceControl() = true

    override fun autoDetectInterfaceControl(fd: Int) {
        check(vpn.protect(fd))
    }

    override fun findConnectionOwner(
        protocol: Int,
        src: String,
        srcPort: Int,
        dst: String,
        dstPort: Int,
    ): ConnectionOwner {
        val id =
            cm.getConnectionOwnerUid(
                protocol,
                InetSocketAddress(src, srcPort),
                InetSocketAddress(dst, dstPort),
            )
        require(id >= 0)
        val names = vpn.packageManager.getPackagesForUid(id)?.toList().orEmpty()
        return ConnectionOwner().apply {
            userId = id
            userName = names.firstOrNull().orEmpty()
            setAndroidPackageNames(Strings(names))
        }
    }

    private fun Cap.isInternet() =
        hasCapability(Cap.NET_CAPABILITY_INTERNET) && hasCapability(Cap.NET_CAPABILITY_NOT_VPN)

    @Synchronized
    private fun update() {
        val listener = observer ?: return
        val available =
            cm.allNetworks.mapNotNull { n ->
                val caps = cm.getNetworkCapabilities(n) ?: return@mapNotNull null
                val name = cm.getLinkProperties(n)?.interfaceName ?: return@mapNotNull null
                val nic = runCatching { Nic.getByName(name) }.getOrNull() ?: return@mapNotNull null
                if (caps.isInternet()) Triple(n, caps, nic) else null
            }
        val best =
            available.maxByOrNull { (n, c, _) ->
                (if (c.hasCapability(Cap.NET_CAPABILITY_VALIDATED)) 8 else 0) +
                    (if (n == cm.activeNetwork) 4 else 0) +
                    (if (c.hasCapability(Cap.NET_CAPABILITY_NOT_METERED)) 2 else 0) +
                    (if (c.hasTransport(Cap.TRANSPORT_WIFI)) 1 else 0)
            }
        val change = network != best?.first
        network = best?.first
        if (best != null) {
            listener.updateDefaultInterface(
                best.third.name,
                best.third.index,
                !best.second.hasCapability(Cap.NET_CAPABILITY_NOT_METERED),
                false,
            )
        } else listener.updateDefaultInterface("", -1, false, false)
        if (change) vpn.networkChanged(network)
    }

    override fun startDefaultInterfaceMonitor(listener: InterfaceUpdateListener) {
        observer = listener
        val cb =
            object : ConnectivityManager.NetworkCallback() {
                override fun onAvailable(n: Network) = update()

                override fun onLost(n: Network) = update()

                override fun onCapabilitiesChanged(n: Network, c: Cap) = update()

                override fun onLinkPropertiesChanged(n: Network, p: LinkProperties) = update()
            }
        callback = cb
        cm.registerNetworkCallback(
            NetworkRequest.Builder()
                .addCapability(Cap.NET_CAPABILITY_INTERNET)
                .addCapability(Cap.NET_CAPABILITY_NOT_VPN)
                .build(),
            cb,
        )
        update()
    }

    @Synchronized
    fun release() {
        observer = null
        callback?.let { runCatching { cm.unregisterNetworkCallback(it) } }
        callback = null
    }

    override fun closeDefaultInterfaceMonitor(listener: InterfaceUpdateListener?) = release()

    override fun getInterfaces(): NetworkInterfaceIterator {
        val items =
            cm.allNetworks
                .mapNotNull { n ->
                    val cap = cm.getNetworkCapabilities(n) ?: return@mapNotNull null
                    if (!cap.isInternet()) return@mapNotNull null
                    val props = cm.getLinkProperties(n) ?: return@mapNotNull null
                    val iface = props.interfaceName ?: return@mapNotNull null
                    val nic =
                        runCatching { Nic.getByName(iface) }.getOrNull() ?: return@mapNotNull null
                    NetworkInterface().apply {
                        name = iface
                        index = nic.index
                        setMTU(runCatching { nic.mtu }.getOrDefault(1500))
                        flags = OsConstants.IFF_UP or OsConstants.IFF_RUNNING
                        metered = !cap.hasCapability(Cap.NET_CAPABILITY_NOT_METERED)
                        type =
                            when {
                                cap.hasTransport(Cap.TRANSPORT_WIFI) -> Libbox.InterfaceTypeWIFI
                                cap.hasTransport(Cap.TRANSPORT_CELLULAR) ->
                                    Libbox.InterfaceTypeCellular
                                cap.hasTransport(Cap.TRANSPORT_ETHERNET) ->
                                    Libbox.InterfaceTypeEthernet
                                else -> Libbox.InterfaceTypeOther
                            }
                        addresses =
                            Strings(
                                props.linkAddresses.map {
                                    it.address.hostAddress!!.substringBefore('%') +
                                        "/" +
                                        it.prefixLength
                                }
                            )
                        setDNSServer(Strings(props.dnsServers.mapNotNull { it.hostAddress }))
                        gateway =
                            Strings(
                                props.routes
                                    .filter { it.isDefaultRoute }
                                    .mapNotNull { it.gateway?.hostAddress }
                            )
                    }
                }
                .iterator()
        return object : NetworkInterfaceIterator {
            override fun next() = items.next()

            override fun hasNext() = items.hasNext()
        }
    }

    override fun serviceStop() = vpn.disconnect()

    override fun getSystemProxyStatus() = SystemProxyStatus()

    override fun serviceReload() = Unit

    override fun setSystemProxyEnabled(enabled: Boolean) = Unit

    override fun writeDebugMessage(s: String?) = Unit

    override fun triggerNativeCrash() = Unit

    override fun includeAllNetworks() = false

    override fun underNetworkExtension() = false

    override fun underAppStore() = false

    override fun usePlatformBridge() = false

    override fun usePlatformShell() = false

    override fun registerMyInterface(name: String?) = Unit

    override fun clearDNSCache() = Unit

    override fun localDNSTransport(): LocalDNSTransport? = null

    override fun readWIFIState(): WIFIState? = null

    override fun tailscaleHostname() = "Android"

    override fun startNeighborMonitor(listener: NeighborUpdateListener?) = Unit

    override fun closeNeighborMonitor(listener: NeighborUpdateListener?) = Unit

    override fun sendNotification(n: Notification?) = Unit

    override fun cancelNotification(s: String?, id: Int) = Unit

    override fun checkPlatformShell() = throw UnsupportedOperationException()

    override fun lookupSFTPServer(): String = throw UnsupportedOperationException()

    override fun readSystemSSHHostKey(): String = throw UnsupportedOperationException()

    override fun lookupUser(name: String?): PlatformUser = throw UnsupportedOperationException()

    override fun createBridge(options: BridgeOptions?): BridgeSession =
        throw UnsupportedOperationException()

    override fun openShellSession(
        user: PlatformUser?,
        cmd: String?,
        args: StringIterator?,
        dir: String?,
        a: Int,
        b: Int,
    ): ShellSession = throw UnsupportedOperationException()

    override fun connectSSHAgent(): Int = throw UnsupportedOperationException()
}

internal class Meter : CommandClientHandler {
    private val events = EngineEvents(journal)
    @Volatile private var closed = false

    fun totals() = events.totals(up, down)

    fun close() {
        closed = true
        totals()
    }

    @Volatile var up = 0L
    @Volatile var down = 0L

    override fun writeStatus(s: StatusMessage) {
        up = s.uplinkTotal
        down = s.downlinkTotal
    }

    override fun connected() = Unit

    override fun disconnected(s: String?) {
        if (!closed) journal.warning("MeterDisconnected")
    }

    override fun clearLogs() = Unit

    override fun initializeClashMode(m: StringIterator?, s: String?) = Unit

    override fun updateClashMode(s: String?) = Unit

    override fun setDefaultLogLevel(level: Int) = Unit

    override fun writeConnectionEvents(e: ConnectionEvents?) = Unit

    override fun writeGroups(g: OutboundGroupIterator?) = Unit

    override fun writeOutbounds(o: OutboundGroupItemIterator?) = Unit

    override fun writeLogs(l: LogIterator?) {
        if (closed || l == null) return
        try {
            while (l.hasNext() && !closed) {
                val entry = l.next()
                val level = entry.level
                if (level in 0..4) events.observe(level, entry.message.orEmpty())
            }
        } catch (_: Exception) {
            journal.warning("LogReadFailed")
        }
    }
}
