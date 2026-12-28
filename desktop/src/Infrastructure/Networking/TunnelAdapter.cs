// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace RelativeProxy;

/// <summary>
/// Выбор свободного имени TUN и проверка интерфейса текущего сеанса перед разрешением трафика.
/// </summary>
internal static class TunnelAdapter
{
    /// <summary>
    /// Выбрать имя под общей блокировкой сетевого процесса.
    /// </summary>
    /// <returns>Свободное имя, одинаковое для проверки конфигурации и запуска.</returns>
    public static string ChooseName() => ChooseName(NetworkInterface.GetAllNetworkInterfaces()
        .Select(adapter => (adapter.Name, adapter.OperationalStatus)));

    /// <summary>
    /// Активный одноимённый туннель исключает второй запуск. Неактивные интерфейсы сохраняют свои имена.
    /// </summary>
    /// <param name="interfaces">Снимок имён и состояний Windows, включая интерфейсы без IP.</param>
    /// <returns>Основное имя или первый свободный вариант с числовым суффиксом.</returns>
    internal static string ChooseName(IEnumerable<(string Name, OperationalStatus Status)> interfaces)
    {
        var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, status) in interfaces)
        {
            occupied.Add(name);
            if (string.Equals(name, TunnelConfig.Adapter, StringComparison.OrdinalIgnoreCase) &&
                status is not (OperationalStatus.Down or OperationalStatus.NotPresent))
                throw new DisplayError("Имя RelativeProxy занято. Проверьте другие запущенные туннели.", EventId.AdapterBusy);
        }

        string candidate = TunnelConfig.Adapter;
        for (int suffix = 2; occupied.Contains(candidate); suffix++)
            candidate = $"{TunnelConfig.Adapter}-{suffix}";
        return candidate;
    }

    /// <summary>
    /// Не позволить ядру открыть чужой интерфейс, появившийся за время проверки конфигурации.
    /// </summary>
    /// <param name="name">Имя, переданное в конфигурацию ядра.</param>
    public static void CheckAvailable(string name)
    {
        if (NetworkInterface.GetAllNetworkInterfaces().Any(adapter => name.Equals(adapter.Name, StringComparison.OrdinalIgnoreCase)))
            throw new DisplayError("Имя туннеля занято во время запуска. Повторите подключение.", EventId.AdapterBusy);
    }

    /// <summary>
    /// Получить идентификатор только для работающего интерфейса с обоими адресами туннеля.
    /// </summary>
    /// <param name="name">Имя, переданное ядру.</param>
    /// <returns>Проверенный LUID или ноль, пока интерфейс не готов.</returns>
    public static ulong ReadyLuid(string name)
    {
        var adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(candidate =>
            name.Equals(candidate.Name, StringComparison.OrdinalIgnoreCase) &&
            candidate.OperationalStatus == OperationalStatus.Up);
        if (adapter == null)
            return 0;

        var properties = adapter.GetIPProperties();
        var addresses = properties.UnicastAddresses.Select(ip => ip.Address).ToArray();
        if (!addresses.Contains(IPAddress.Parse(TunnelConfig.V4)) || !addresses.Contains(IPAddress.Parse(TunnelConfig.V6)))
            return 0;

        uint index = (uint)properties.GetIPv4Properties().Index;
        return ConvertInterfaceIndexToLuid(index, out ulong luid) == 0 &&
            Guard.ConvertInterfaceAliasToLuid(name, out ulong current) == 0 && current == luid ? luid : 0;
    }

    /// <summary>
    /// Найти LUID по индексу интерфейса, с которого прочитаны адреса.
    /// </summary>
    /// <param name="index">Индекс интерфейса Windows.</param>
    /// <param name="luid">Локальный идентификатор интерфейса.</param>
    /// <returns>Ноль при успехе или код ошибки Windows.</returns>
    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint ConvertInterfaceIndexToLuid(uint index, out ulong luid);
}
