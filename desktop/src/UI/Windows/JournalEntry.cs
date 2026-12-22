using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    internal sealed class JournalEntry
    {
        public readonly string Raw, Time, Level, Title, Detail;

        static readonly Dictionary<string, string> Titles = new Dictionary<string, string>
        {
            ["AppStart"] = "Клиент запущен",
            ["AppExit"] = "Клиент закрыт",
            ["TestHttp"] = "Проверка HTTP",
            ["TestHttps"] = "Проверка HTTPS",
            ["StartHttp"] = "Подключение по HTTP",
            ["StartHttps"] = "Подключение по HTTPS",
            ["TestOk"] = "Прокси отвечает",
            ["UserDisconnect"] = "Отключение по запросу",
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

        public JournalEntry(string line)
        {
            Raw = line;
            var parts = line.Split(' ');
            Time = parts[1].TrimEnd('Z');
            Level = parts[2];
            string Field(string key)
            {
                var member = parts.FirstOrDefault(value => value.StartsWith(key + "=", StringComparison.Ordinal));
                return member?.Substring(key.Length + 1);
            }

            var name = Field("event") ?? "Event";
            Title = Titles.TryGetValue(name, out var label) ? label : name;
            if (Field("code") != null)
                Title += "  ·  " + Field("code");

            var detail = new List<string>();
            if (name == "Traffic")
            {
                detail.Add("Прокси " + Field("proxyAttempts"));
                detail.Add("Напрямую " + Field("directAttempts"));
                detail.Add("Со сбоями " + Field("affectedFlows"));
            }
            else
            {
                var target = Field("domain") ?? Field("target");
                if (target != null)
                    detail.Add(target);
                string route = Field("route");
                if (route != null)
                    detail.Add(route == "direct" ? "Напрямую" : route == "proxy" ? "Прокси" : "Блокировка");
                if (Field("network") != null)
                    detail.Add(Field("network").ToUpperInvariant());
                if (Field("age") != null)
                    detail.Add(Field("age"));
                if (Field("ms") != null)
                    detail.Add(Field("ms") + " мс");
                if (Field("rules") != null)
                    detail.Add("Правил " + Field("rules"));
                if (Field("version") != null)
                    detail.Add("Версия " + Field("version"));
                if (Field("probesOk") != null)
                    detail.Add("Успешно " + Field("probesOk") + "  ·  Сбоев " + Field("probesFailed"));
            }
            Detail = detail.Count == 0 ? "Сеанс  ·  " + Field("session") : string.Join("  ·  ", detail);
        }
    }
}
