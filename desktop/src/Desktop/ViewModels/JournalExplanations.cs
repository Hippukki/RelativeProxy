// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;

namespace RelativeProxy;

/// <remarks>Пояснения к событиям отображаются локально и не добавляются в экспорт.</remarks>
internal sealed partial class JournalEntry
{
    /// <summary>
    /// Разделить источник, этап и возраст соединения. Возраст может включать время полезной работы.
    /// </summary>
    /// <param name="field">Получение проверенного поля по имени.</param>
    /// <returns>Доступный контекст без догадок о пропущенных полях.</returns>
    static string DescribeStage(Func<string, string> field)
    {
        var parts = new List<string>();
        var source = field("component") switch
        {
            "inbound" => field("input") switch
            {
                "probe" => "Локальная проверка выхода", "tun" => "Вход TUN", _ => "Вход сетевого ядра"
            },
            "outbound" => "Выход сетевого ядра", "router" => "Выбор маршрута",
            "connection" => "Соединение", "dns" => "Служба DNS", "engine" => "Сетевое ядро",
            _ => null
        };
        if (source != null) parts.Add(source);
        if (source != null && field("component") != "inbound" && field("input") is string input)
            parts.Add(input == "probe" ? "Проверка выхода" : "TUN");
        var phase = field("phase") switch
        {
            "open" => "Установка соединения", "handshake" => "Подтверждение соединения",
            "resolve" => "Поиск адреса", "setup" => "Подготовка соединения",
            "transfer" => "Обработка соединения", "upload" => "Отправка данных",
            "download" => "Получение данных", "read" => "Чтение", "write" => "Запись", _ => null
        };
        if (phase != null) parts.Add(phase);
        if (field("age") is string age) parts.Add("Возраст соединения " + Duration(age));
        if (field("rule") is string rule) parts.Add("Правило №" + rule);
        if (field("inbound") is string address && field("target") != address)
            parts.Add("Адрес на входе " + address);
        if (field("next_ms") is string next) parts.Add("Следующая проверка через " + next + " мс");
        return string.Join("  ·  ", parts);
    }

    /// <summary>
    /// Перевести единицы длительности ядра без округления.
    /// </summary>
    /// <param name="age">Возраст в формате ядра.</param>
    /// <returns>Числа с русскими обозначениями единиц времени.</returns>
    static string Duration(string age) => age.Replace('.', ',').Replace("ms", " мс").Replace("us", " мкс")
        .Replace("ns", " нс").Replace("h", " ч ").Replace("m", " мин ").Replace("s", " с").TrimEnd();

    /// <summary>
    /// Пояснить результат проверки отдельно от событий отдельных потоков.
    /// </summary>
    /// <param name="name">Код события.</param>
    /// <param name="field">Получение проверенного поля по имени.</param>
    /// <returns>Расшифровка события без идентификаторов и исходных сообщений.</returns>
    static string Explain(string name, Func<string, string> field) => name switch
    {
        "ProbeChallenge" => "Локальный модуль запросил авторизацию перед проверкой выхода. Это штатный этап. Результат проверки учитывается отдельно.",
        "ProbeAuthFailed" => "Локальный модуль не принял авторизацию проверки. При повторении переподключите туннель.",
        "ExitCheckFailed" => field("reason") switch
        {
            "timeout" => "Сервис проверки выхода не ответил вовремя.",
            "dns" => "Не удалось получить адрес сервиса проверки через DNS.",
            "tls" => "Не удалось установить защищённое соединение с сервисом проверки.",
            "proxy" => "Не удалось открыть канал проверки через локальный HTTP-вход.",
            "http" => "Сервис проверки выхода вернул ошибку HTTP.",
            "response" => "Не удалось прочитать ответ сервиса проверки выхода.",
            "transport" => "Соединение с сервисом проверки не удалось установить или оно прервалось.",
            _ => "Проверить выход не удалось. Более точной причины нет."
        },
        "ExitCheckRestored" => "После предыдущего сбоя контрольный запрос через этот выход прошёл успешно.",
        "Failed" or "EngineMessage" when field("component") == "inbound" =>
            "Ядро сообщило о сбое при обработке входящего соединения. Точную причину распознать не удалось.",
        "Failed" or "EngineMessage" => "Ядро не передало распознаваемую причину. Для сопоставления событий откройте техническую запись.",
        "Timeout" when field("phase") == "open" => "Не удалось установить соединение с адресом назначения за отведённое время.",
        "Timeout" when field("phase") == "handshake" => "Ядро открыло исходящее соединение, но не успело подтвердить подключение на входе.",
        "Timeout" => "Истекло время ожидания одной сетевой операции. По этому событию нельзя судить о состоянии всего туннеля.",
        "HttpStatus" or "ProxyRejected" when field("code") == "407" => "Прокси запросил авторизацию. Проверьте логин, пароль и поддержку Basic.",
        "HttpStatus" when field("code") == "403" => "Прокси запретил запрос. Проверьте разрешённые адреса и порты.",
        "HttpStatus" when field("code") == "502" => "Прокси не смог выполнить запрос к адресу назначения. Проверьте доступность адреса через выбранный выход.",
        "HttpStatus" => "Прокси вернул ошибку HTTP при открытии соединения.",
        "DnsNameError" => "Сервер DNS сообщил, что такого домена нет. Проверьте имя сайта.",
        "DnsFailure" or "DnsServerFailure" or "DnsRefused" => "Получить ответ DNS не удалось. Проверьте доступность домена и выбранный маршрут.",
        "MissingDnsMapping" => "У виртуального IP больше нет связи с доменом. Повторите запрос из приложения.",
        "AddressInUse" => "Другой процесс уже использует этот адрес или порт.",
        "NoBuffers" => "Системе не хватило ресурсов для сетевой операции. Проверьте количество открытых соединений.",
        "Refused" => "Получен отказ при попытке подключения. Проверьте адрес и порт.",
        "Unreachable" => "Через выбранную сеть не удалось достичь адреса назначения.",
        "Certificate" or "TlsAuthFailed" or "ProxyTlsFailed" => "Проверьте имя узла, сертификат и время на компьютере.",
        "Closed" or "Aborted" or "BrokenPipe" or "Reset" => "Завершилось отдельное соединение. Если страница не загрузилась, повторите запрос.",
        "RouteRejected" => "Подключение отклонено правилом маршрутизации.",
        "AdapterBusy" => "Уже существует адаптер с таким именем. Проверьте другие запущенные туннели.",
        "Online" => "Туннель готов. Доступность отдельных адресов зависит от их маршрутов.",
        "StartManaged" => "Началась проверка выходов для групп и остального трафика.",
        "TunnelReady" => "Виртуальный сетевой адаптер запущен. Проверка доступности выходов выполняется отдельно.",
        "WfpArmed" => "Фильтры Windows включены для защиты от обхода туннеля.",
        "Overflow" or "LogOverflow" => "Часть событий не вошла в журнал из-за переполнения очереди.",
        "Traffic" => "Сводка с начала сеанса. Одно соединение может дать несколько сообщений.",
        _ => ""
    };
}
