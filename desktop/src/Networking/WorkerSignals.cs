// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// Сигналы для контроллера от защищённого канала и наблюдения за таблицей маршрутов Windows.
    /// </summary>
    internal sealed class WorkerSignals
    {
        /// <summary>
        /// Последний номер подключения расширения, монотонный в пределах сеанса.
        /// </summary>
        int generation;

        /// <summary>
        /// Действующий номер подключения либо ноль после закрытия связи.
        /// </summary>
        int browser;

        /// <summary>
        /// Признак сбоя сохранения статистики. Новая проверка записи возможна при переподключении.
        /// </summary>
        volatile bool storageFailed;

        /// <summary>
        /// Путь приложений до адаптера подтверждается отдельно от доступности выходов ядра.
        /// </summary>
        public volatile bool RoutesReady = true;

        /// <summary>
        /// Отозвать подтверждение возможности продолжать трафик профилей с остановкой.
        /// </summary>
        public void StopMetered() => storageFailed = true;

        /// <summary>
        /// Требуется удерживать ограниченные выходы закрытыми.
        /// </summary>
        public bool StorageFailed => storageFailed;

        /// <summary>
        /// Передать номер текущей подписки контроллеру запросов регионов.
        /// </summary>
        /// <returns>Действующий номер связи.</returns>
        public int BrowserConnection() => RoutesReady ? Volatile.Read(ref browser) : 0;

        /// <summary>
        /// Изменить интерес расширения без изменения маршрутов.
        /// </summary>
        /// <param name="enabled">Признак подключения подтверждённого моста.</param>
        public void SetBrowser(bool enabled) => Volatile.Write(ref browser, enabled ? ++generation : 0);
    }
}
