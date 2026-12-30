// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;

namespace RelativeProxy
{
    /// <summary>
    /// Представление проверенной записи журнала в окне Windows.
    /// </summary>
    internal sealed class JournalEntry
    {
        /// <summary>
        /// Полная строка для просмотра и копирования.
        /// </summary>
        public string Raw { get; }

        /// <summary>
        /// Время события в UTC.
        /// </summary>
        public string Time { get; }

        /// <summary>
        /// Уровень события для фильтрации.
        /// </summary>
        public string Level { get; }

        /// <summary>
        /// Локальный идентификатор попытки подключения.
        /// </summary>
        public string Session { get; }

        /// <summary>
        /// Подпись уровня в таблице событий.
        /// </summary>
        public string LevelName => Level switch { "ERROR" => "Ошибка", "WARNING" => "Предупреждение", _ => "Информация" };

        /// <summary>
        /// Цвет уровня в теме клиента.
        /// </summary>
        public string Tone => Level switch { "ERROR" => "Rose", "WARNING" => "Gold", _ => "Mint" };

        /// <summary>
        /// Название события и код ошибки при наличии.
        /// </summary>
        public string Title { get; }

        /// <summary>
        /// Краткие сведения для второй строки.
        /// </summary>
        public string Detail { get; }

        /// <summary>
        /// Русские названия событий по коду.
        /// </summary>
        static readonly Dictionary<string, string> Titles = new Dictionary<string, string>
        {
            ["AdapterBusy"] = "Имя туннеля занято",
            ["AlreadyRunning"] = "Туннель уже используется",
            ["SettingsUnavailable"] = "Настройки недоступны",
            ["AppStart"] = "Клиент запущен",
            ["AppExit"] = "Клиент закрыт",
            ["TestHttp"] = "Проверка HTTP",
            ["TestHttps"] = "Проверка HTTPS",
            ["StartHttp"] = "Подключение по HTTP",
            ["StartHttps"] = "Подключение по HTTPS",
            ["StartManaged"] = "Подключение по правилам",
            ["SubscriptionUpdated"] = "Список серверов обновлён",
            ["SubscriptionFailed"] = "Проверьте подписку",
            ["TrafficWarning"] = "Достигнут порог расхода",
            ["TrafficStopped"] = "Профиль остановлен по лимиту",
            ["TrafficUnavailable"] = "Статистика недоступна",
            ["GroupChanged"] = "Выход группы изменён",
            ["GroupStopped"] = "Трафик группы остановлен",
            ["TestOk"] = "Прокси отвечает",
            ["UserDisconnect"] = "Отключение по запросу",
            ["WorkerSettingsInvalid"] = "Не удалось подготовить настройки подключения",
            ["WorkerConnected"] = "Сетевой процесс готов",
            ["ProxyResolved"] = "Адрес прокси получен",
            ["ConfigChecked"] = "Конфигурация проверена",
            ["WfpArmed"] = "Блокировка включена",
            ["ProxyAccepted"] = "Прокси принял подключение",
            ["TunnelReady"] = "Туннель запущен",
            ["RoutesPending"] = "Ожидание маршрутов Windows",
            ["ProbeOk"] = "Проверка связи пройдена",
            ["DnsFailed"] = "Сбой проверки DNS",
            ["TcpFailed"] = "Сбой проверки TCP",
            ["TlsFailed"] = "Сбой проверки TLS",
            ["TlsAuthFailed"] = "Ошибка сертификата",
            ["Online"] = "Подключено",
            ["Degraded"] = "Связь не подтверждена",
            ["Stopped"] = "Отключено",
            ["AccessBlocked"] = "Выход заблокирован",
            ["ProtectionUnverified"] = "Защита не подтверждена",
            ["RecoveryRequired"] = "Требуется восстановление",
            ["RoutesFull"] = "Всё через прокси",
            ["RoutesSplitDirect"] = "Напрямую по умолчанию",
            ["RoutesSplitProxy"] = "Прокси по умолчанию",
            ["Traffic"] = "Статистика соединений",
            ["HttpStatus"] = "Ответ прокси",
            ["Timeout"] = "Время ожидания истекло",
            ["Unreachable"] = "Адрес недоступен",
            ["Refused"] = "Соединение отклонено",
            ["Aborted"] = "Соединение прервано",
            ["BrokenPipe"] = "Канал закрыт",
            ["Reset"] = "Соединение сброшено",
            ["Closed"] = "Соединение закрыто",
            ["DnsFailure"] = "Ошибка DNS",
            ["DnsNameError"] = "Домен не найден",
            ["DnsServerFailure"] = "Сбой сервера DNS",
            ["DnsRefused"] = "Запрос DNS отклонён",
            ["MissingDnsMapping"] = "Адрес устарел",
            ["RouteRejected"] = "Блокировка по правилу",
            ["Certificate"] = "Ошибка сертификата",
            ["EngineMessage"] = "Событие сетевого модуля",
            ["SessionFailed"] = "Ошибка подключения",
            ["ProxyRejected"] = "Прокси отклонил запрос",
            ["RestoreRequested"] = "Восстановление сети",
            ["RestoreOk"] = "Сеть восстановлена",
            ["RestoreFailed"] = "Сбой восстановления",
            ["Cancelled"] = "Операция отменена",
            ["Failed"] = "Ошибка сети",
            ["TlsHandshake"] = "Ошибка согласования TLS"
        };

        /// <summary>
        /// Разобрать строку журнала и подготовить подписи.
        /// </summary>
        /// <param name="line">Строка из локального журнала.</param>
        public JournalEntry(string line)
        {
            int split = line.IndexOf(" | ", StringComparison.Ordinal);
            Raw = split < 0 ? line : line.Substring(0, split);
            var parts = Raw.Split(' ');
            Time = parts[1].TrimEnd('Z');
            Level = parts[2];
            var fields = ParseFields(parts);
            string Field(string key) => fields.TryGetValue(key, out var value) ? value : null;

            Session = Field("session");
            var name = Field("event") ?? "Event";
            Title = Titles.TryGetValue(name, out var label) ? label : name;
            if (Field("code") != null)
                Title += "  ·  " + Field("code");

            Detail = split < 0 ? Describe(name, Field) : line.Substring(split + 3);
        }

        /// <summary>
        /// Собрать именованные поля за один проход.
        /// </summary>
        /// <param name="parts">Части записи, разделённые пробелом.</param>
        /// <returns>Первое значение каждого поля.</returns>
        static Dictionary<string, string> ParseFields(string[] parts)
        {
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int fieldIndex = 3; fieldIndex < parts.Length; fieldIndex++)
            {
                int separator = parts[fieldIndex].IndexOf('=');
                if (separator <= 0)
                    continue;
                string key = parts[fieldIndex].Substring(0, separator);
                if (!fields.ContainsKey(key))
                    fields.Add(key, parts[fieldIndex].Substring(separator + 1));
            }
            return fields;
        }

        /// <summary>
        /// Составить пояснение к событию.
        /// </summary>
        /// <param name="name">Код события.</param>
        /// <param name="field">Получение значения по имени поля.</param>
        /// <returns>Сведения о соединении или идентификатор сеанса.</returns>
        static string Describe(string name, Func<string, string> field)
        {
            var detail = new List<string>();
            if (name == "Traffic")
            {
                if (field("vpnAttempts") != null)
                    detail.Add("VPN " + field("vpnAttempts"));
                detail.Add("Прокси " + field("proxyAttempts"));
                detail.Add("Напрямую " + field("directAttempts"));
                detail.Add("Со сбоями " + field("affectedFlows"));
            }
            else
            {
                var target = field("domain") ?? field("target");
                if (target != null)
                    detail.Add(target);
                string route = field("route");
                if (route != null)
                    detail.Add(route == "direct" ? "Напрямую" : route == "proxy" ? "Прокси" : route == "vpn" ? "VPN" : "Блокировка");
                if (field("network") != null)
                    detail.Add(field("network").ToUpperInvariant());
                if (field("age") != null)
                    detail.Add(field("age"));
                if (field("ms") != null)
                    detail.Add(field("ms") + " мс");
                if (field("rules") != null)
                    detail.Add("Правил " + field("rules"));
                if (field("version") != null)
                    detail.Add("Версия " + field("version"));
                if (field("probesOk") != null)
                    detail.Add("Успешно " + field("probesOk") + "  ·  Сбоев " + field("probesFailed"));
            }
            return detail.Count == 0 ? "Сеанс  ·  " + field("session") : string.Join("  ·  ", detail);
        }
    }
}
