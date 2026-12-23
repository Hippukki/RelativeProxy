// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;

namespace RelativeProxy
{
    /// <summary>
    /// Планировщик проверок доступности туннеля.
    /// </summary>
    internal sealed class ConnectionHealth
    {
        /// <summary>
        /// Период ожидания готовности маршрутов в миллисекундах.
        /// </summary>
        const int StartupMs = 15000;

        /// <summary>
        /// Интервал штатных проверок в миллисекундах.
        /// </summary>
        const int NormalMs = 60000;

        /// <summary>
        /// Интервал повторных проверок при сбое в миллисекундах.
        /// </summary>
        const int RetryMs = 15000;

        /// <summary>
        /// Признак начального ожидания маршрутов.
        /// </summary>
        bool starting = true;

        /// <summary>
        /// Число неудачных проб при запуске.
        /// </summary>
        int failures;

        /// <summary>
        /// Срок следующей проверки от начала наблюдения в миллисекундах.
        /// </summary>
        public long NextMs { get; private set; }

        /// <summary>
        /// Текущий код состояния для главного окна.
        /// </summary>
        public string Code { get; private set; }

        /// <summary>
        /// Пояснение к результату последней проверки.
        /// </summary>
        public string Message { get; private set; }

        /// <summary>
        /// Обновить состояние и назначить следующую проверку.
        /// </summary>
        /// <param name="result">Результат пробы.</param>
        /// <param name="now">Время от запуска в миллисекундах.</param>
        /// <returns>Истина при изменении кода или сообщения.</returns>
        public bool Record(RouteResult result, long now)
        {
            string code, text;
            if (result == RouteResult.Ready)
            {
                code = "ONLINE";
                text = "Маршрут к 1.1.1.1 через RelativeProxy подтверждён. DNS и TLS работают.";
                starting = false;
                NextMs = now + NormalMs;
            }
            else if (starting && now < StartupMs && result != RouteResult.TlsHandshake && result != RouteResult.LocalError)
            {
                code = "STARTING";
                switch (result)
                {
                    case RouteResult.WaitingForRoutes:
                        text = "Ожидаем маршруты Windows для виртуального адаптера.";
                        break;
                    case RouteResult.Dns:
                        text = "Ожидаем ответ DNS через туннель.";
                        break;
                    case RouteResult.Tcp:
                        text = "Проверяем доступность контрольного адреса по TCP.";
                        break;
                    default:
                        text = "Ждём завершения проверки TLS через туннель.";
                        break;
                }
                int delay = result == RouteResult.WaitingForRoutes ? 500 : Math.Min(3000, 1000 * (++failures));
                NextMs = Math.Min(StartupMs, now + delay);
            }
            else
            {
                starting = false;
                code = "DEGRADED";
                NextMs = now + RetryMs;
                switch (result)
                {
                    case RouteResult.WaitingForRoutes:
                        text = "Контрольные адреса недоступны через TUN. Проверьте другие VPN и маршруты Windows.";
                        break;
                    case RouteResult.Dns:
                        text = "Нет корректного ответа DNS через TUN. Повтор через 15 с.";
                        break;
                    case RouteResult.Tcp:
                        text = "DNS работает. Не удалось открыть TCP к 1.1.1.1:443. Повтор через 15 с.";
                        break;
                    case RouteResult.TlsHandshake:
                        text = "Ошибка TLS для cloudflare-dns.com. Проверьте сертификат и время на ПК.";
                        break;
                    case RouteResult.Tls:
                        text = "DNS работает. Нет подтверждения TLS для cloudflare-dns.com. Повтор через 15 с.";
                        break;
                    default:
                        text = "Не удалось проверить маршруты Windows. Повтор через 15 с.";
                        break;
                }
            }
            bool changed = Code != code || Message != text;
            Code = code;
            Message = text;
            return changed;
        }
    }
}
