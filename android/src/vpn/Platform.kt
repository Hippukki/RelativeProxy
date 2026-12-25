// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities as Cap
import android.net.NetworkRequest
import android.net.VpnService
import io.nekohasekai.libbox.*
import java.net.InetSocketAddress
import java.net.NetworkInterface as Nic

/**
 * Адаптер сетевых функций Android для libbox.
 *
 * @property vpn Служба текущего туннеля или контекст приложения для проверки до запуска VPN.
 * @property open Создание интерфейса с возвратом дескриптора TUN.
 * @property changedNetwork Уведомление о смене или потере физической сети.
 * @property stop Обработчик запроса ядра на остановку VPN.
 */
internal class Platform(
    private val vpn: Context,
    private val open: () -> Int,
    private val changedNetwork: (Network?) -> Unit,
    private val stop: () -> Unit,
) : PlatformInterface, CommandServerHandler {
    /** Системная служба управления сетями. */
    private val cm = vpn.getSystemService(ConnectivityManager::class.java)

    /** Зарегистрированный обработчик изменений сети. */
    private var callback: ConnectivityManager.NetworkCallback? = null

    /** Подписчик ядра на смену основного интерфейса. */
    private var observer: InterfaceUpdateListener? = null

    /** Последняя выбранная сеть. */
    @Volatile private var network: Network? = null

    /**
     * Открыть интерфейс с параметрами приложения.
     *
     * @param options Параметры, предложенные ядром.
     * @return Дескриптор VPN.
     */
    override fun openTun(options: TunOptions) = open()

    /**
     * Разрешить управление исходящими сокетами через Android.
     *
     * @return Истина для системного механизма исключения сокетов.
     */
    override fun usePlatformAutoDetectInterfaceControl() = vpn is VpnService

    /**
     * Исключить исходящий сокет ядра из VPN.
     *
     * @param fd Дескриптор сокета.
     */
    override fun autoDetectInterfaceControl(fd: Int) {
        if (vpn is VpnService) check(vpn.protect(fd))
    }

    /**
     * Определить приложение по конечным точкам соединения.
     *
     * @param protocol Номер протокола.
     * @param src Адрес источника.
     * @param srcPort Порт источника.
     * @param dst Адрес назначения.
     * @param dstPort Порт назначения.
     * @return UID владельца и связанные с ним пакеты.
     */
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

    /**
     * Проверить доступность маршрута в интернет вне VPN.
     *
     * @return Истина для подходящей физической сети.
     */
    private fun Cap.isInternet() =
        hasCapability(Cap.NET_CAPABILITY_INTERNET) && hasCapability(Cap.NET_CAPABILITY_NOT_VPN)

    /**
     * Собрать доступные интерфейсы с сетевыми параметрами.
     *
     * @return Снимки физических интерфейсов для выбора и передачи ядру.
     */
    private fun adapters(): List<NetworkAdapter> =
        cm.allNetworks.mapNotNull { current ->
            val cap = cm.getNetworkCapabilities(current) ?: return@mapNotNull null
            if (!cap.isInternet()) return@mapNotNull null
            val props = cm.getLinkProperties(current) ?: return@mapNotNull null
            val name = props.interfaceName ?: return@mapNotNull null
            val nic = runCatching { Nic.getByName(name) }.getOrNull() ?: return@mapNotNull null
            NetworkAdapter(current, cap, props, nic)
        }

    /** Выбрать основной интерфейс и известить ядро о смене сети. */
    @Synchronized
    private fun update() {
        val listener = observer ?: return
        val available = adapters()
        val active = cm.activeNetwork
        val best = available.maxByOrNull { it.priority(active) }
        val changed = network != best?.network
        network = best?.network
        listener.updateDefaultInterface(
            best?.nic?.name.orEmpty(),
            best?.nic?.index ?: -1,
            best?.metered ?: false,
            false,
        )
        if (changed) changedNetwork(network)
    }

    /**
     * Подписаться на изменения физических сетей.
     *
     * @param listener Получатель сведений об интерфейсе.
     */
    override fun startDefaultInterfaceMonitor(listener: InterfaceUpdateListener) {
        observer = listener
        val cb =
            object : ConnectivityManager.NetworkCallback() {
                /**
                 * Обновить выбор при появлении сети.
                 *
                 * @param network Появившаяся сеть.
                 */
                override fun onAvailable(network: Network) = update()

                /**
                 * Обновить выбор при потере сети.
                 *
                 * @param network Потерянная сеть.
                 */
                override fun onLost(network: Network) = update()

                /**
                 * Пересмотреть выбор после изменения возможностей сети.
                 *
                 * @param network Изменённая сеть.
                 * @param capabilities Новые возможности.
                 */
                override fun onCapabilitiesChanged(network: Network, capabilities: Cap) = update()

                /**
                 * Обновить выбор после изменения параметров канала.
                 *
                 * @param network Изменённая сеть.
                 * @param properties Новые параметры.
                 */
                override fun onLinkPropertiesChanged(network: Network, properties: LinkProperties) =
                    update()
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

    /** Снять системную подписку и освободить слушателя. */
    @Synchronized
    fun release() {
        observer = null
        callback?.let { runCatching { cm.unregisterNetworkCallback(it) } }
        callback = null
    }

    /**
     * Завершить наблюдение за основным интерфейсом.
     *
     * @param listener Слушатель ядра.
     */
    override fun closeDefaultInterfaceMonitor(listener: InterfaceUpdateListener?) = release()

    /**
     * Передать ядру снимки сетевых интерфейсов.
     *
     * @return Итератор доступных подключений.
     */
    override fun getInterfaces(): NetworkInterfaceIterator {
        val items = adapters().map { it.toInterface() }.iterator()
        return object : NetworkInterfaceIterator {
            /**
             * Получить следующее подключение.
             *
             * @return Очередной интерфейс libbox.
             */
            override fun next() = items.next()

            /**
             * Проверить остаток списка интерфейсов.
             *
             * @return Истина при наличии следующего элемента.
             */
            override fun hasNext() = items.hasNext()
        }
    }

    /** Передать службе команду остановки. */
    override fun serviceStop() = stop()

    /**
     * Сообщить о состоянии системного прокси.
     *
     * @return Пустые настройки системного прокси.
     */
    override fun getSystemProxyStatus() = SystemProxyStatus()

    /** Пропустить неподдерживаемую перезагрузку службы. */
    override fun serviceReload() = Unit

    /**
     * Оставить настройки системного прокси без изменений.
     *
     * @param enabled Состояние, запрошенное ядром.
     */
    override fun setSystemProxyEnabled(enabled: Boolean) = Unit

    /**
     * Отбросить отладочное сообщение ядра.
     *
     * @param message Исходный текст сообщения.
     */
    override fun writeDebugMessage(message: String?) = Unit

    /** Игнорировать запрос тестового сбоя. */
    override fun triggerNativeCrash() = Unit

    /**
     * Уточнить режим захвата всех сетей.
     *
     * @return Ложь для текущей реализации VPN.
     */
    override fun includeAllNetworks() = false

    /**
     * Проверить режим Network Extension.
     *
     * @return Ложь на Android.
     */
    override fun underNetworkExtension() = false

    /**
     * Проверить режим распространения через App Store.
     *
     * @return Ложь на Android.
     */
    override fun underAppStore() = false

    /**
     * Проверить поддержку системного моста.
     *
     * @return Ложь для данного клиента.
     */
    override fun usePlatformBridge() = false

    /**
     * Проверить поддержку командной оболочки.
     *
     * @return Ложь для данного клиента.
     */
    override fun usePlatformShell() = false

    /**
     * Пропустить регистрацию интерфейса ядром.
     *
     * @param name Предложенное имя интерфейса.
     */
    override fun registerMyInterface(name: String?) = Unit

    /** Оставить системный кеш DNS без изменений. */
    override fun clearDNSCache() = Unit

    /**
     * Запросить локальный транспорт DNS.
     *
     * @return Значение null при использовании DNS из конфигурации ядра.
     */
    override fun localDNSTransport(): LocalDNSTransport? = null

    /**
     * Пропустить чтение сведений о Wi-Fi.
     *
     * @return Значение null без передачи имени сети.
     */
    override fun readWIFIState(): WIFIState? = null

    /**
     * Получить общее имя платформы.
     *
     * @return Строка Android без имени устройства.
     */
    override fun tailscaleHostname() = "Android"

    /**
     * Пропустить подписку на события соседних устройств.
     *
     * @param listener Слушатель ядра.
     */
    override fun startNeighborMonitor(listener: NeighborUpdateListener?) = Unit

    /**
     * Пропустить закрытие неиспользуемой подписки.
     *
     * @param listener Слушатель ядра.
     */
    override fun closeNeighborMonitor(listener: NeighborUpdateListener?) = Unit

    /**
     * Пропустить уведомление ядра.
     *
     * @param notification Предложенное уведомление.
     */
    override fun sendNotification(notification: Notification?) = Unit

    /**
     * Пропустить отмену уведомления ядра.
     *
     * @param tag Метка уведомления.
     * @param id Номер уведомления.
     */
    override fun cancelNotification(tag: String?, id: Int) = Unit

    /**
     * Отклонить проверку командной оболочки.
     *
     * @throws UnsupportedOperationException Операция не поддерживается клиентом.
     */
    override fun checkPlatformShell() = throw UnsupportedOperationException()

    /**
     * Отклонить запрос сервера SFTP.
     *
     * @throws UnsupportedOperationException Операция не поддерживается клиентом.
     */
    override fun lookupSFTPServer(): String = throw UnsupportedOperationException()

    /**
     * Отклонить чтение системного ключа SSH.
     *
     * @throws UnsupportedOperationException Операция не поддерживается клиентом.
     */
    override fun readSystemSSHHostKey(): String = throw UnsupportedOperationException()

    /**
     * Отклонить поиск системной учётной записи.
     *
     * @param name Имя пользователя.
     * @throws UnsupportedOperationException Операция не поддерживается клиентом.
     */
    override fun lookupUser(name: String?): PlatformUser = throw UnsupportedOperationException()

    /**
     * Отклонить создание системного моста.
     *
     * @param options Параметры моста.
     * @throws UnsupportedOperationException Операция не поддерживается клиентом.
     */
    override fun createBridge(options: BridgeOptions?): BridgeSession =
        throw UnsupportedOperationException()

    /**
     * Отклонить запуск командной оболочки.
     *
     * @param user Запрошенная учётная запись.
     * @param cmd Команда.
     * @param args Аргументы.
     * @param dir Рабочий каталог.
     * @param firstOption Первый параметр терминала.
     * @param secondOption Второй параметр терминала.
     * @throws UnsupportedOperationException Клиент не открывает сеансы командной оболочки.
     */
    override fun openShellSession(
        user: PlatformUser?,
        cmd: String?,
        args: StringIterator?,
        dir: String?,
        firstOption: Int,
        secondOption: Int,
    ): ShellSession = throw UnsupportedOperationException()

    /**
     * Отклонить подключение к агенту SSH.
     *
     * @throws UnsupportedOperationException Операция не поддерживается клиентом.
     */
    override fun connectSSHAgent(): Int = throw UnsupportedOperationException()
}
