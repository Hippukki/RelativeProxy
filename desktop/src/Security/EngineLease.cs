// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// Владелец динамического сеанса WFP с разрешениями для сетевого ядра.
    /// </summary>
    /// <remarks>Закрытие сеанса снимает только временные разрешения ядра.</remarks>
    internal sealed class EngineLease : IDisposable
    {
        /// <summary>
        /// Дескриптор, действующий до первого освобождения сеанса.
        /// </summary>
        IntPtr handle;

        /// <summary>
        /// Принять открытый сеанс под управление.
        /// </summary>
        /// <param name="handle">Дескриптор динамического сеанса WFP.</param>
        public EngineLease(IntPtr handle)
        {
            this.handle = handle;
        }

        /// <summary>
        /// Закрыть сеанс и снять временные разрешения.
        /// </summary>
        public void Dispose()
        {
            var session = Interlocked.Exchange(ref handle, IntPtr.Zero);
            if (session != IntPtr.Zero)
                Guard.FwpmEngineClose0(session);
        }
    }
}
