// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy;

/// <summary>
/// Ручной HTTP/HTTPS-профиль, его проверка и отдельный сценарий входа без записи.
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
    /// Разрешить запись только после подтверждения работоспособности.
    /// </summary>
    private readonly ToggleField remember;

    /// <summary>
    /// Результат разового входа. Прямое сохранение не запускает сеанс.
    /// </summary>
    private ClientSettings login;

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
        Sheet = new SheetViewModel(current == null ? "Новый профиль" : "Изменить профиль",
            current == null ? "Сохранить и выбрать" : "Сохранить", true);
        name = Sheet.Add(new TextField("Название профиля", current?.Name) { MaxLength = 28 });
        scheme = Sheet.Add(new ChoiceField("Протокол прокси", ["HTTP", "HTTPS"], draft?.Scheme == "http" ? 0 : 1));
        Sheet.Add(client.Sheets.Action("Как выбрать протокол", "CircleHelp", () => client.Sheets.Tell("HTTP или HTTPS?",
            "Выберите протокол самого прокси. HTTPS требует действительного сертификата. При HTTP данные входа передаются серверу без шифрования.")));
        host = Sheet.Add(new TextField("Адрес сервера", draft?.Host) { MaxLength = 253 });
        port = Sheet.Add(new TextField("Порт", draft?.Port.ToString()) { MaxLength = 5 });
        user = Sheet.Add(new TextField("Логин", draft?.User, true) { MaxLength = 256 });
        pass = Sheet.Add(new TextField("Пароль", draft?.Password, true) { MaxLength = 768, CanReveal = true });
        Sheet.Note("Для сохранения используется диспетчер учётных данных Windows.");
        remember = Sheet.Add(new ToggleField("Сохранить после успешного входа") { Enabled = !running });
        if (running)
            Sheet.Note("Отключите туннель для проверки или разового входа.", "Gold");
        else
        {
            Sheet.Add(client.Sheets.Action("Проверить", "Activity", Check));
            Sheet.Add(client.Sheets.Action("Подключить", "Power", async () =>
            {
                if (await Submit(true))
                    client.Sheets.Close(Sheet, true);
            }, "Без флажка вход будет разовым. Название не требуется."));
        }
        Sheet.Submit = () => Submit(false);
        Sheet.Closing += () => user.Value = pass.Value = "";
    }

    /// <summary>
    /// Запускать туннель только после выхода из формы.
    /// </summary>
    /// <returns>Завершение редактора или передача входа клиенту.</returns>
    internal async Task Show()
    {
        if (await client.Sheets.Open(Sheet) && login != null)
            await client.ConnectLogin(login, remember.Value);
    }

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
    /// Не менять активный профиль при обычном редактировании. При входе передать данные без записи до проверки.
    /// </summary>
    /// <param name="connect">Пользователь выбрал подключение.</param>
    /// <returns>Редактор можно закрыть.</returns>
    private async Task<bool> Submit(bool connect)
    {
        var profile = Input();
        var slots = settings.Connections.Where(c => c.Manual).Select(c => new ProfileSlot(c.Slot, c.Name)).ToArray();
        var entry = connect && (!remember.Value || string.IsNullOrWhiteSpace(name.Value))
            ? slots.FirstOrDefault(slot => slot.Id == original?.Slot)
            : ProfileSlot.Create(slots, name.Value, original?.Slot ?? 0);
        var next = settings.WithLogin(profile, entry, !connect || remember.Value);
        if (!connect && original != null)
            next.ActiveId = settings.ActiveId;
        if (connect && !new SessionPlan(next).Servers.ContainsKey(next.ActiveId))
            throw new DisplayError("Этот профиль не входит в действующие правила. Сохраните его и выберите режим одного подключения.");
        string id = entry == null ? next.ActiveId : next.Connections.Single(c => c.Slot == entry.Id).Id;
        if (!await RouteReview.Confirm(client, settings, next, null, id))
            return false;
        if (connect)
            login = next;
        else
            await client.SaveAsync(next);
        return true;
    }
}
