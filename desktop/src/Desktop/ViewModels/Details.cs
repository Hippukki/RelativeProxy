// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <summary>
/// Название, источник и оформление объекта в окне сведений.
/// </summary>
internal sealed record DetailsHeader(string Title, string Subtitle, string Icon, string Tone, GroupStyle Badge);

/// <summary>
/// Отдельное пояснение к маршруту или предупреждение под списком правил.
/// </summary>
internal sealed record HintItem(string Text, bool Warning = false);

/// <summary>
/// Одна ступень приоритета. Номер отражает порядок проверки условий.
/// </summary>
internal sealed record PriorityItem(int Number, string Text);

/// <summary>
/// Дата и время в часовом поясе компьютера. Метка приходит в секундах Unix.
/// </summary>
internal sealed class LocalDateItem(string label, long timestamp)
{
    /// <summary>
    /// Назначение отметки времени.
    /// </summary>
    public string Label { get; } = label;

    /// <summary>
    /// Локальное время события для обеих частей строки.
    /// </summary>
    private readonly DateTime? local = timestamp >= DateTimeOffset.MinValue.ToUnixTimeSeconds() &&
        timestamp <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
        ? DateTimeOffset.FromUnixTimeSeconds(timestamp).LocalDateTime : null;

    /// <summary>
    /// Название месяца исключает неоднозначность дня и месяца при разных региональных настройках.
    /// </summary>
    public string Date => local?.ToString("d MMM yyyy", CultureInfo.GetCultureInfo("ru-RU")).Replace(". ", " ") ?? "Нет данных";

    /// <summary>
    /// Часы и минуты в 24-часовом формате.
    /// </summary>
    public string Time => local?.ToString("HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>
/// Снимок проверки конкретного выхода. Устаревший адрес и страна из названия сервера не подставляются.
/// </summary>
internal sealed class CheckItem
{
    /// <summary>
    /// Время контрольного HTTPS-запроса в миллисекундах, если получен ответ.
    /// </summary>
    public int? Milliseconds { get; }

    /// <summary>
    /// Подтверждённый внешний IP без адреса, порта или реквизитов сервера.
    /// </summary>
    public string Address { get; }

    /// <summary>
    /// Код страны для флага в строке выхода.
    /// </summary>
    public string Code { get; }

    /// <summary>
    /// Страна по ответу службы проверки.
    /// </summary>
    public string Country => Countries.Name(Code) ?? "Нет данных";

    /// <summary>
    /// Пояснение вместо показателей, если они недоступны.
    /// </summary>
    public string Status { get; }

    /// <summary>
    /// Время последней попытки. До первого запроса строки времени нет.
    /// </summary>
    public LocalDateItem CheckedAt { get; }

    /// <summary>
    /// Копирование доступно только для подтверждённого IP.
    /// </summary>
    public ICommand Copy { get; }

    /// <summary>
    /// Отделить результат замера от доступности сведений о стране и адресе.
    /// </summary>
    /// <param name="reading">Последний замер либо отсутствие проверки.</param>
    /// <param name="host">Владелец окна и кратких уведомлений.</param>
    /// <param name="expired">Доступ по подписке уже истёк.</param>
    public CheckItem(ExitReading reading, SheetHost host, bool expired = false)
    {
        if (expired || reading == null)
        {
            Status = expired ? "Истёк доступ" : "Подключение ещё не проверяли";
            return;
        }

        CheckedAt = new LocalDateItem(reading.Available ? "Проверено" : "Последняя проверка", reading.Time);
        if (!reading.Available)
        {
            Status = "Выход не ответил";
            return;
        }

        Milliseconds = reading.Milliseconds;
        Address = reading.Exit?.Address;
        Code = reading.Exit?.Country;
        if (Address != null)
            Copy = new RelayCommand(() => CopyAddress(host));
    }

    /// <summary>
    /// Передать в буфер только значение IP, не выводя его повторно в уведомлении.
    /// </summary>
    /// <param name="host">Текущий стек панелей.</param>
    private void CopyAddress(SheetHost host)
    {
        if (host.Current is not { } sheet || !sheet.Items.Contains(this)) return;
        try
        {
            Clipboard.SetText(Address);
            sheet.Error = null;
            host.Notify("IP-адрес скопирован");
        }
        catch (Exception) { sheet.Error = "Буфер обмена занят. Повторите копирование."; }
    }
}
