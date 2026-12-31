// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy;

/// <summary>
/// Единое подтверждение для запуска туннеля, проверки списка и редактора профиля.
/// </summary>
internal static class HttpWarning
{
    /// <summary>
    /// За один раз запросить согласие для всех HTTP-прокси операции, включая резервные.
    /// </summary>
    /// <param name="client">Владелец диалога и локальных предпочтений.</param>
    /// <param name="records">Фактически используемые профили.</param>
    /// <param name="action">Подпись кнопки продолжения.</param>
    /// <returns>Разрешено продолжить операцию.</returns>
    internal static Task<bool> Confirm(MainViewModel client, IEnumerable<ConnectionRecord> records, string action)
    {
        var pending = records.Where(record => record.Server.Scheme == "http" && !client.Local.Confirmed(record))
            .DistinctBy(record => record.Id).ToArray();
        if (pending.Length == 0)
            return Task.FromResult(true);
        var names = pending.Select(record => record.Name + " · " + record.Server.Proxy().Address).ToArray();
        return Ask(client.Sheets, names, action, () => client.Local.RememberHttp(pending));
    }

    /// <summary>
    /// Предупредить о передаче реквизитов и предложить запомнить явно подтверждённый выбор.
    /// </summary>
    /// <param name="host">Стек открытых форм.</param>
    /// <param name="proxies">Названия и адреса без реквизитов.</param>
    /// <param name="action">Подпись кнопки продолжения.</param>
    /// <param name="remember">Сохранение согласия при включённом переключателе.</param>
    /// <param name="draft">Запись на диск возможна только после сохранения профиля.</param>
    /// <returns>Пользователь подтвердил действие.</returns>
    internal static Task<bool> Ask(SheetHost host, string[] proxies, string action, Func<Task> remember, bool draft = false)
    {
        var sheet = new SheetViewModel("HTTP без шифрования", action) { IsDialog = true };
        sheet.Note("Логин и пароль передаются до прокси открытым текстом.", "Gold");
        sheet.Heading(proxies.Length == 1 ? "Прокси" : "Прокси без шифрования · " + proxies.Length);
        sheet.Note(string.Join(Environment.NewLine, proxies), "Text");
        var choice = sheet.Add(new ToggleField(proxies.Length == 1
            ? "Больше не спрашивать для этого прокси" : "Больше не спрашивать для этих прокси",
            detail: draft ? "Выбор сохранится на этом компьютере вместе с профилем."
                : "При подключении и проверке на этом компьютере."));
        sheet.Submit = async () =>
        {
            if (choice.Value)
                await remember();
            return true;
        };
        return host.Open(sheet);
    }
}
