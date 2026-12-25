// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;

/// <summary>
/// Хранилище в памяти для миграции из двух ячеек и моделирования отказов записи и очистки.
/// </summary>
internal sealed class SettingsFixture
{
    /// <summary>
    /// Содержимое имитации диспетчера учётных данных.
    /// </summary>
    readonly Dictionary<string, Profile> credentials;

    /// <summary>
    /// Первая ячейка старого формата для повторного использования после удаления.
    /// </summary>
    public ProfileSlot Work { get; } = new ProfileSlot(3, "Работа");

    /// <summary>
    /// Реальная логика хранения с изолированными источниками данных.
    /// </summary>
    public SettingsStore Store { get; }

    /// <summary>
    /// Сохранённые байты, допускающие подмену для проверки повреждённого файла.
    /// </summary>
    public byte[] File { get; set; }

    /// <summary>
    /// Имитировать отказ замены файла настроек.
    /// </summary>
    public bool FailWrite { get; set; }

    /// <summary>
    /// Отказать в удалении старой записи после успешной фиксации новой.
    /// </summary>
    public bool DenyCleanup { get; set; }

    /// <summary>
    /// Число обращений к старому формату, включая прерванные попытки.
    /// </summary>
    public int Migrations { get; private set; }

    /// <summary>
    /// Количество оставшихся записей с данными входа.
    /// </summary>
    public int CredentialCount => credentials.Count;

    /// <summary>
    /// Подключить два старых профиля и назначить второй активным.
    /// </summary>
    /// <param name="work">Первый пример прокси.</param>
    /// <param name="personal">Выбранный до переноса профиль.</param>
    public SettingsFixture(Profile work, Profile personal)
    {
        credentials = new Dictionary<string, Profile> { ["3"] = work, ["9"] = personal };
        Store = new SettingsStore(() => File?.ToArray(), Replace, Migrate, key => credentials.GetValueOrDefault(key),
            (profile, key, name) => credentials.Add(key, profile), Forget);
    }

    /// <summary>
    /// Скопировать данные до очистки временного буфера вызывающей стороной.
    /// </summary>
    /// <param name="bytes">Новая версия файла.</param>
    void Replace(byte[] bytes)
    {
        if (FailWrite)
            throw new IOException("Disk");
        File = bytes.ToArray();
    }

    /// <summary>
    /// Повторить перенос с выбранной девятой ячейкой и вложенными доменными правилами.
    /// </summary>
    /// <returns>Снимок нового формата до фиксации.</returns>
    ClientSettings Migrate()
    {
        Migrations++;
        var slots = new[] { Work, new ProfileSlot(9, "Личный") };
        return ClientSettings.Migrate(slots, slot => credentials[slot.Id.ToString()], 9, TrafficPlan.Sample());
    }

    /// <summary>
    /// Удалить только одну запись либо вернуть системный отказ доступа.
    /// </summary>
    /// <param name="key">Ссылка на учётные данные.</param>
    void Forget(string key)
    {
        if (DenyCleanup)
            throw new Win32Exception(5);
        credentials.Remove(key);
    }
}
