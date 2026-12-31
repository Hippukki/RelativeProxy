// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace RelativeProxy;

/// <summary>
/// Выбор пользователя на этом компьютере. Не входит в настройки подключения и переносимые пакеты.
/// </summary>
internal sealed class DesktopPreferences
{
    /// <summary>
    /// Содержимое отдельного файла текущего пользователя Windows.
    /// </summary>
    [DataContract]
    private sealed class State
    {
        /// <summary>
        /// Ручное сворачивание меню, независимо от ширины окна.
        /// </summary>
        [DataMember(Name = "menuCollapsed")]
        public bool MenuCollapsed { get; set; }

        /// <summary>
        /// Постоянный идентификатор профиля и адрес прокси без реквизитов.
        /// </summary>
        [DataMember(Name = "http")]
        public Dictionary<string, string> Http { get; set; }
    }

    /// <summary>
    /// Только фоновые записи сериализуются. Интерфейс читает последний неизменяемый снимок.
    /// </summary>
    private readonly object sync = new();

    /// <summary>
    /// Атомарная замена защищённого файла либо работа только в памяти.
    /// </summary>
    private readonly Action<byte[]> write;

    /// <summary>
    /// Согласия публикуются только после успешной записи.
    /// </summary>
    private volatile Dictionary<string, string> http = new();

    /// <summary>
    /// При ошибке чтения на диске могли остаться согласия для старых реквизитов.
    /// </summary>
    private bool unreadable;

    /// <summary>
    /// Положение меню меняется сразу, даже если локальный файл временно недоступен.
    /// </summary>
    private volatile bool collapsed;

    /// <summary>
    /// Явный выбор компактного меню.
    /// </summary>
    internal bool MenuCollapsed => collapsed;

    /// <summary>
    /// Показывать действие сброса, только если есть запомненные подтверждения.
    /// </summary>
    internal bool HasHttpConfirmations => http.Count != 0;

    /// <summary>
    /// Восстановить локальные предпочтения. Без читаемого снимка все предупреждения включены.
    /// </summary>
    /// <param name="read">Чтение защищённого файла.</param>
    /// <param name="write">Атомарная замена содержимого.</param>
    internal DesktopPreferences(Func<byte[]> read = null, Action<byte[]> write = null)
    {
        this.write = write;
        try
        {
            if (read?.Invoke() is not { } bytes)
                return;
            var state = SettingsCodec.Read<State>(bytes);
            collapsed = state.MenuCollapsed;
            http = state.Http ?? new();
        }
        catch (Exception) { unreadable = true; }
    }

    /// <summary>
    /// Применить положение меню и сохранить его вместе с актуальными подтверждениями.
    /// </summary>
    /// <param name="value">Свернуть меню.</param>
    /// <returns>Окончание записи.</returns>
    internal Task SetMenuCollapsed(bool value)
    {
        collapsed = value;
        return Task.Run(() => { lock (sync) Save(http); });
    }

    /// <summary>
    /// Проверить согласие именно для данного профиля и адреса.
    /// </summary>
    /// <param name="record">Сохранённое подключение.</param>
    /// <returns>Можно пропустить вопрос о передаче данных по HTTP.</returns>
    internal bool Confirmed(ConnectionRecord record) =>
        record.Server.Scheme == "http" && http.TryGetValue(record.Id, out var address) && address == record.Server.Proxy().Address;

    /// <summary>
    /// Запомнить только показанные в диалоге профили.
    /// </summary>
    /// <param name="records">Подтверждённые HTTP-прокси.</param>
    /// <returns>Окончание записи.</returns>
    internal Task RememberHttp(ConnectionRecord[] records) => Task.Run(() =>
    {
        lock (sync)
        {
            var next = new Dictionary<string, string>(http);
            foreach (var record in records)
                next[record.Id] = record.Server.Proxy().Address;
            Save(next);
        }
    });

    /// <summary>
    /// Включить предупреждения для всех прокси, сохранив положение меню.
    /// </summary>
    /// <returns>Окончание записи.</returns>
    internal Task ResetHttpConfirmations() => Task.Run(() => { lock (sync) Save(new()); });

    /// <summary>
    /// Перед записью настроек отозвать согласие для удалённых и изменённых серверов.
    /// Сравнение реквизитов происходит в памяти, без копирования паролей в локальный файл.
    /// </summary>
    /// <param name="before">Прежние профили.</param>
    /// <param name="after">Новый снимок.</param>
    internal void ForgetChanged(ClientSettings before, ClientSettings after)
    {
        lock (sync)
        {
            if (!HasHttpConfirmations && !unreadable)
                return;
            var servers = after.Connections.ToDictionary(record => record.Id, record => record.Server);
            if (unreadable)
            {
                if (before.Connections.Any(record => record.Server.Scheme == "http" &&
                    !record.Server.SameConnection(servers.GetValueOrDefault(record.Id))))
                    Save(new());
                return;
            }
            var keep = before.Connections.Where(record => Confirmed(record) &&
                record.Server.SameConnection(servers.GetValueOrDefault(record.Id)))
                .ToDictionary(record => record.Id, record => http[record.Id]);
            if (keep.Count != http.Count)
                Save(keep);
        }
    }

    /// <summary>
    /// Заменить снимок под общей блокировкой всех фоновых записей.
    /// </summary>
    /// <param name="next">Подтверждения после изменения.</param>
    private void Save(Dictionary<string, string> next)
    {
        try
        {
            write?.Invoke(SettingsCodec.Write(new State { MenuCollapsed = collapsed, Http = next }));
            http = next;
            unreadable = false;
        }
        catch (Exception)
        {
            throw new DisplayError("Не удалось сохранить локальные настройки. Проверьте доступ к файлам приложения.");
        }
    }
}
