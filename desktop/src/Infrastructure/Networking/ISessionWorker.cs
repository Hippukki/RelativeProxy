// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;

namespace RelativeProxy;

/// <summary>
/// Канал одного сетевого процесса. В тестах можно воспроизвести его отчёты без UAC и изменения сети.
/// </summary>
internal interface ISessionWorker
{
    /// <summary>
    /// Выполнить один сеанс до закрытия канала.
    /// </summary>
    /// <param name="settings">Снимок на момент запуска.</param>
    /// <param name="budgets">Восстановленные счётчики.</param>
    /// <param name="report">Последовательный поток отчётов.</param>
    void Run(ClientSettings settings, TrafficSeed[] budgets, Action<string, string> report);

    /// <summary>
    /// Изменить запрос региона для расширения Chrome.
    /// </summary>
    /// <param name="active">Есть потребитель данных браузера.</param>
    void RequestBrowser(bool active);

    /// <summary>
    /// Закрыть выходы с обязательным ограничением расхода.
    /// </summary>
    void StopMetered();

    /// <summary>
    /// Запросить остановку, в том числе до открытия канала.
    /// </summary>
    void Disconnect();
}
