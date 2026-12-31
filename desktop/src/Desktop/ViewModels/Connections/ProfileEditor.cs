// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy;

/// <summary>
/// Проверка и сохранение HTTP/HTTPS-профиля без изменения маршрутов.
/// </summary>
internal sealed class ProfileEditor
{
    /// <summary>
    /// Контекст вызова, включая действующие лимиты.
    /// </summary>
    private readonly MainViewModel client;

    /// <summary>
    /// Снимок на момент открытия.
    /// </summary>
    private readonly ClientSettings settings;

    /// <summary>
    /// Редактируемый профиль или новый вход.
    /// </summary>
    private readonly ConnectionRecord original;

    /// <summary>
    /// Поля сохраняют значения при возврате из проверки.
    /// </summary>
    private readonly TextField name, host, port, user, pass;

    /// <summary>
    /// Протокол до самого прокси.
    /// </summary>
    private readonly ChoiceField scheme;

    /// <summary>
    /// Параметры формы и кнопки подтверждения.
    /// </summary>
    internal SheetViewModel Sheet { get; }

    /// <summary>
    /// Подготовить форму без автоматической проверки сервера.
    /// </summary>
    /// <param name="owner">Клиент.</param>
    /// <param name="current">Сохранённый профиль либо null.</param>
    public ProfileEditor(MainViewModel owner, ConnectionRecord current)
    {
        client = owner;
        settings = owner.Settings;
        original = current;
        var draft = current?.Server.Proxy();
        bool running = client.Running != null;
        Sheet = new SheetViewModel(current == null ? "Новый профиль" : "Изменить профиль", "Сохранить", true);
        name = Sheet.Add(new TextField("Название профиля", current?.Name) { MaxLength = 28 });
        scheme = Sheet.Add(new ChoiceField("Протокол прокси", ["HTTP", "HTTPS"], draft?.Scheme == "http" ? 0 : 1));
        Sheet.Add(client.Sheets.Action("Как выбрать протокол", "CircleHelp", () => client.Sheets.Tell("HTTP или HTTPS?",
            "Выберите протокол самого прокси. HTTPS требует действительного сертификата. При HTTP данные входа передаются серверу без шифрования.")));
        host = Sheet.Add(new TextField("Адрес сервера", draft?.Host) { MaxLength = 253 });
        port = Sheet.Add(new TextField("Порт", draft?.Port.ToString()) { MaxLength = 5 });
        user = Sheet.Add(new TextField("Логин", draft?.User, true) { MaxLength = 256 });
        pass = Sheet.Add(new TextField("Пароль", draft?.Password, true) { MaxLength = 768, CanReveal = true });
        Sheet.Note("Для сохранения используется диспетчер учётных данных Windows.");
        if (running)
            Sheet.Note("Отключите туннель для проверки.", "Gold");
        else
            Sheet.Add(client.Sheets.Action("Проверить", "Activity", Check));
        if (current == null)
            Sheet.Note("После сохранения назначьте прокси в разделе «Маршруты».");
        Sheet.Submit = Submit;
        Sheet.Closing += () => user.Value = pass.Value = "";
    }

    /// <summary>
    /// Открыть форму профиля.
    /// </summary>
    /// <returns>Завершение редактора.</returns>
    internal Task Show() => client.Sheets.Open(Sheet);

    /// <summary>
    /// Применить валидацию адреса и реквизитов из доменной модели.
    /// </summary>
    /// <returns>Проверенные данные подключения.</returns>
    private Profile Input() => new(scheme.Index == 1 ? "https" : "http", host.Value, port.Value.Trim(), user.Value, pass.Value);

    /// <summary>
    /// Проверить CONNECT без запуска системного туннеля.
    /// </summary>
    /// <returns>Завершение проверки.</returns>
    private async Task Check()
    {
        var profile = Input();
        Sheet.Busy = true;
        Sheet.CanApply = false;
        try
        {
            if (original != null)
            {
                var blocked = await Task.Run(() => client.Archive.Closed(settings), Sheet.Token);
                if (Sheet.Closed)
                    return;
                if (blocked.Contains(original.Id))
                    throw new DisplayError("Проверка остановлена по лимиту. Откройте раздел «Трафик».");
            }
            if (profile.Scheme == "http" && !await client.Sheets.Ask("Проверка HTTP",
                "Пароль передаётся до прокси без шифрования.", "Проверить"))
                return;
            var clock = Stopwatch.StartNew();
            await Task.Run(() => Probe.CheckProxy(profile, Probe.Resolve(profile, Sheet.Token)), Sheet.Token);
            if (!Sheet.Closed)
                await client.Sheets.Tell("Прокси отвечает", "Сервер принял CONNECT за " + clock.ElapsedMilliseconds + " мс. Сеть не менялась.", "Mint");
        }
        finally
        {
            Sheet.Busy = false;
            Sheet.CanApply = true;
        }
    }

    /// <summary>
    /// Показать маршруты, которые используют редактируемый сервер, до сохранения изменений.
    /// </summary>
    /// <returns>Редактор можно закрыть после записи.</returns>
    private async Task<bool> Submit()
    {
        var profile = Input();
        var slots = settings.Connections.Where(c => c.Manual).Select(c => new ProfileSlot(c.Slot, c.Name)).ToArray();
        var entry = ProfileSlot.Create(slots, name.Value, original?.Slot ?? 0);
        var next = settings.Copy();
        var server = next.Put(entry, profile);
        if (!await RouteReview.Confirm(client, settings, next, null, server.Id))
            return false;
        await client.SaveAsync(next);
        return true;
    }
}
