// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Одна проверка GeoJS, привязанная к IP и стране независимо измеренного выхода.
    /// </summary>
    internal sealed class BrowserLookup : IDisposable
    {
        /// <summary>
        /// Адрес и страна выхода на момент отправки.
        /// </summary>
        public readonly ExitInfo Expected;

        /// <summary>
        /// Отмена пробы при смене выхода, отключении браузера или завершении сессии.
        /// </summary>
        readonly CancellationTokenSource cancellation = new CancellationTokenSource();

        /// <summary>
        /// Запрос, который не задерживает обработку лимитов и переключений.
        /// </summary>
        public readonly Task<RegionData> Request;

        /// <summary>
        /// Начать запрос только через ограниченный вход конкретного профиля.
        /// </summary>
        /// <param name="id">Идентификатор подтверждённого профиля.</param>
        /// <param name="expected">IP и страна по последней успешной пробе.</param>
        /// <param name="fetch">Загрузка через выделенный порт проверки.</param>
        public BrowserLookup(string id, ExitInfo expected, Func<string, CancellationToken, Task<byte[]>> fetch)
        {
            Expected = expected;
            Request = Measure(id, fetch, cancellation.Token);
        }

        /// <summary>
        /// При ротации IP, неверной стране или ошибке сети не применять регион к сайту.
        /// </summary>
        /// <param name="id">Выбранный выход.</param>
        /// <param name="fetch">Загрузка ответа по заданному направлению.</param>
        /// <param name="cancel">Отмена проверки.</param>
        /// <returns>Проверенный регион либо явное состояние ошибки.</returns>
        async Task<RegionData> Measure(string id, Func<string, CancellationToken, Task<byte[]>> fetch, CancellationToken cancel)
        {
            try
            {
                var response = await fetch(ExitRoute.SelectionTag(id), cancel).ConfigureAwait(false);
                return RegionData.Parse(response, Expected);
            }
            catch (Exception) { return RegionData.Failed; }
        }

        /// <summary>
        /// Остановить запрос и освободить регистрацию отмены.
        /// </summary>
        public void Dispose()
        {
            cancellation.Cancel();
            cancellation.Dispose();
        }
    }
}
