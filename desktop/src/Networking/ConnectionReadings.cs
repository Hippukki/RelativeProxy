// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Координатор фоновых измерений задержки и адреса выхода.
    /// </summary>
    internal sealed class ConnectionReadings
    {
        /// <summary>
        /// Запрос сведений о выходе через туннель.
        /// </summary>
        readonly Func<CancellationToken, ExitInfo> lookup;

        /// <summary>
        /// Измерение времени установки TCP-соединения.
        /// </summary>
        readonly Func<CancellationToken, int> ping;

        /// <summary>
        /// Сигнал прекращения измерений.
        /// </summary>
        readonly CancellationToken token;

        /// <summary>
        /// Время первого подключения к прокси в миллисекундах.
        /// </summary>
        int initial;

        /// <summary>
        /// Текущая задача определения выхода.
        /// </summary>
        Task<ExitInfo> exitJob;

        /// <summary>
        /// Текущая задача измерения задержки.
        /// </summary>
        Task<int> pingJob;

        /// <summary>
        /// Настроить измерения на время сеанса.
        /// </summary>
        /// <param name="first">Задержка первого подключения в миллисекундах.</param>
        /// <param name="fetch">Запрос выхода.</param>
        /// <param name="measure">Измеритель задержки.</param>
        /// <param name="cancel">Сигнал отмены.</param>
        public ConnectionReadings(int first, Func<CancellationToken, ExitInfo> fetch,
            Func<CancellationToken, int> measure, CancellationToken cancel)
        {
            initial = first;
            lookup = fetch;
            ping = measure;
            token = cancel;
        }

        /// <summary>
        /// Выполнить необязательное измерение.
        /// </summary>
        /// <typeparam name="T">Тип измеряемого показателя.</typeparam>
        /// <param name="measure">Функция измерения.</param>
        /// <param name="cancel">Сигнал отмены.</param>
        /// <returns>Измеренное значение или значение по умолчанию при сбое.</returns>
        static T Optional<T>(Func<CancellationToken, T> measure, CancellationToken cancel)
        {
            try
            {
                return measure(cancel);
            }
            catch (Exception) { return default(T); }
        }

        /// <summary>
        /// Обновить набор измерений после проверки туннеля.
        /// </summary>
        /// <param name="online">Признак успешной проверки.</param>
        public void Checked(bool online)
        {
            exitJob = null;
            pingJob = null;
            if (!online || token.IsCancellationRequested)
                return;
            exitJob = Task.Run(() => Optional(lookup, token), token);
            pingJob = initial > 0 ? Task.FromResult(initial) : Task.Run(() => Optional(ping, token), token);
            initial = 0;
        }

        /// <summary>
        /// Передать готовые показатели без ожидания остальных задач.
        /// </summary>
        /// <param name="say">Обработчик кода и значения показателя.</param>
        public void Publish(Action<string, string> say)
        {
            if (token.IsCancellationRequested)
                return;
            if (pingJob != null && pingJob.Status == TaskStatus.RanToCompletion)
            {
                int ms = pingJob.Result;
                pingJob = null;
                say("PING", ms > 0 ? ms.ToString(CultureInfo.InvariantCulture) : "-");
            }
            if (exitJob != null && exitJob.Status == TaskStatus.RanToCompletion)
            {
                var info = exitJob.Result;
                exitJob = null;
                say("EXIT_IP", info == null ? "-" : info.Encode());
            }
        }
    }
}
