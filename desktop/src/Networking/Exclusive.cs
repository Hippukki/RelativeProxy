// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// Блокировка одновременного управления туннелем в Windows.
    /// </summary>
    internal sealed class Exclusive : IDisposable
    {
        /// <summary>
        /// Глобальный мьютекс клиента.
        /// </summary>
        readonly Mutex gate;

        /// <summary>
        /// Получить исключительный доступ к настройкам туннеля.
        /// </summary>
        /// <exception cref="DisplayError">Туннель уже используется.</exception>
        public Exclusive()
        {
            gate = new Mutex(false, @"Global\RelativeProxy-894d411c-389f-4f89-9308-62cc4cce5905");
            try
            {
                if (!gate.WaitOne(0))
                    throw new DisplayError("Туннель уже используется. Отключите его в работающей копии.", EventId.AlreadyRunning);
            }
            catch (AbandonedMutexException) { }
        }

        /// <summary>
        /// Освободить мьютекс текущего сеанса.
        /// </summary>
        public void Dispose()
        {
            gate.ReleaseMutex();
            gate.Dispose();
        }
    }
}
