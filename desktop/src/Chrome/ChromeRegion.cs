// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace RelativeProxy
{
    /// <summary>
    /// Координатор получения и публикации региона для Chrome.
    /// </summary>
    /// <remarks>Запрашивает регион только при подключённом расширении и подтверждённом выходе через прокси.</remarks>
    internal sealed class ChromeRegion : IDisposable
    {
        /// <summary>
        /// Каталог установки Desktop.
        /// </summary>
        static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;

        /// <summary>
        /// Путь к манифесту Native Messaging.
        /// </summary>
        static readonly string Host = Path.Combine(Root, "bridge", "host.json");

        /// <summary>
        /// Путь к исполняемому файлу моста.
        /// </summary>
        static readonly string Relay = Path.Combine(Root, "bridge", RegionWire.RelayName);

        /// <summary>
        /// Каталог расширения Chrome.
        /// </summary>
        public static readonly string Extension = Path.Combine(Root, "extension");

        /// <summary>
        /// Служба передачи региона подключённым браузерам.
        /// </summary>
        RegionPublisher publisher;

        /// <summary>
        /// Последние сведения о выходе через прокси.
        /// </summary>
        ExitInfo exit;

        /// <summary>
        /// Признак подтверждённой работы туннеля.
        /// </summary>
        bool online;

        /// <summary>
        /// Признак ошибки инициализации связи с Chrome.
        /// </summary>
        bool failed;

        /// <summary>
        /// Последний результат определения региона.
        /// </summary>
        RegionData data;

        /// <summary>
        /// Выполняющийся запрос региона.
        /// </summary>
        Task<RegionData> request;

        /// <summary>
        /// Источник отмены текущего запроса.
        /// </summary>
        CancellationTokenSource cancellation;

        /// <summary>
        /// Время с момента получения результата.
        /// </summary>
        readonly Stopwatch age = new Stopwatch();

        /// <summary>
        /// Активные правила для браузера.
        /// </summary>
        public TrafficPlan Plan = TrafficPlan.All;

        /// <summary>
        /// Признак включённой публикации региона.
        /// </summary>
        public bool Enabled
        {
            get
            {
                return publisher != null;
            }
        }

        /// <summary>
        /// Признак подключения хотя бы одного моста.
        /// </summary>
        public bool Connected
        {
            get
            {
                return publisher != null && publisher.Connected;
            }
        }

        /// <summary>
        /// Признак готовности региона к использованию браузером.
        /// </summary>
        public bool Ready
        {
            get
            {
                return Connected && data != null && data.Ready;
            }
        }

        /// <summary>
        /// Краткое состояние связи для окна настроек.
        /// </summary>
        public string Title
        {
            get
            {
                if (failed || publisher?.Faulted == true)
                    return "Не удалось связаться с Chrome";
                if (!Enabled)
                    return "Связь выключена";
                if (!Connected)
                    return "Ожидание расширения Chrome";
                if (!online)
                    return "Chrome на связи";
                if (!Plan.BrowserUsed)
                    return "Прямое подключение Chrome";
                if (exit == null)
                    return "Ожидаем внешний IP";
                if (data == RegionData.Mismatch)
                    return "Данные о выходе не совпали";
                if (data == RegionData.Failed)
                    return "Не удалось определить регион";
                if (Ready)
                    return Countries.Name(data.Country) + "  ·  " + data.Zone;
                return "Определяем регион…";
            }
        }

        /// <summary>
        /// Пояснение к состоянию связи.
        /// </summary>
        public string Detail
        {
            get
            {
                if (failed || publisher?.Faulted == true)
                    return "Проверьте файлы и права. Повторите настройку связи.";
                if (!Enabled)
                    return "Включите связь и установите расширение в Chrome.";
                if (!Connected)
                    return "Установите расширение или нажмите в нём «Повторить».";
                if (!online)
                    return "Регион определится после подключения.";
                if (!Plan.BrowserUsed)
                    return "Для прямых подключений действует регион браузера.";
                if (data == RegionData.Mismatch)
                    return "Проверьте ротацию IP на прокси. Регион не изменён.";
                if (data == RegionData.Failed || exit == null)
                    return "Повтор при следующей проверке туннеля.";
                return Ready ? "Регион передан в Chrome. Обновите открытые вкладки." : "Запрос через туннель. Сетевые настройки не меняются.";
            }
        }

        /// <summary>
        /// Проверить путь к манифесту в реестре.
        /// </summary>
        /// <returns>Истина, если зарегистрирована эта установка.</returns>
        static bool Registered()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RegionWire.RegistryKey))
                return string.Equals(key?.GetValue("") as string, Host, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Проверить наличие манифестов и исполняемого файла моста.
        /// </summary>
        static void CheckFiles()
        {
            if (!File.Exists(Relay) || !File.Exists(Host) || !File.Exists(Path.Combine(Extension, "manifest.json")))
                throw new FileNotFoundException();
        }

        /// <summary>
        /// Восстановить связь с Chrome по записи в реестре.
        /// </summary>
        public void RestoreRegistration()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                return;
            try
            {
                if (Registered())
                {
                    CheckFiles();
                    publisher = new RegionPublisher(Relay);
                }
            }
            catch { failed = true; }
        }

        /// <summary>
        /// Изменить регистрацию моста и состояние публикации.
        /// </summary>
        /// <param name="enable">Желаемое состояние связи.</param>
        public void SetEnabled(bool enable)
        {
            if (enable == Enabled)
                return;
            if (enable)
            {
                CheckFiles();
                var link = new RegionPublisher(Relay);
                try
                {
                    using (var key = Registry.CurrentUser.CreateSubKey(RegionWire.RegistryKey))
                        key.SetValue("", Host, RegistryValueKind.String);
                }
                catch
                {
                    link.Dispose();
                    throw;
                }
                publisher = link;
                failed = false;
            }
            else
            {
                if (Registered())
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(RegionWire.RegistryKey, true))
                    {
                        if (string.Equals(key?.GetValue("") as string, Host, StringComparison.OrdinalIgnoreCase))
                            key.DeleteValue("", false);
                    }
                }
                Dispose();
                failed = false;
            }
            Tick();
        }

        /// <summary>
        /// Обновить доступность туннеля и сбросить устаревшие сведения.
        /// </summary>
        /// <param name="active">Признак успешной проверки туннеля.</param>
        public void SetTunnel(bool active)
        {
            if (online == active)
                return;
            online = active;
            exit = null;
            Reset();
        }

        /// <summary>
        /// Сопоставить новый адрес выхода с сохранённым регионом.
        /// </summary>
        /// <param name="current">Результат проверки выхода или <see langword="null"/> при отсутствии данных.</param>
        public void SetExit(ExitInfo current)
        {
            if (!online)
                return;
            if (exit?.Address != current?.Address || exit?.Country != current?.Country || data == RegionData.Failed ||
               data == RegionData.Mismatch || age.ElapsedMilliseconds >= 900000)
                Reset();
            exit = current;
            Tick();
        }

        /// <summary>
        /// Отменить запрос и очистить опубликованный регион.
        /// </summary>
        void Reset()
        {
            if (publisher != null)
                publisher.Payload = online ? RegionWire.Pending : RegionWire.Offline;
            if (cancellation != null)
            {
                cancellation.Cancel();
                cancellation.Dispose();
                cancellation = null;
            }
            request = null;
            data = null;
            age.Reset();
        }

        /// <summary>
        /// Обработать изменение связи или завершение запроса региона.
        /// </summary>
        public void Tick()
        {
            if (!Enabled)
                return;
            if (online && !Plan.BrowserUsed)
            {
                if (request != null || data != null)
                    Reset();
                publisher.Payload = RegionWire.Direct;
                return;
            }
            if (!Connected || !online || exit == null)
            {
                if (request != null || data != null)
                    Reset();
                publisher.Payload = online ? RegionWire.Pending : RegionWire.Offline;
                return;
            }
            if (data != null)
                return;
            if (request == null)
            {
                publisher.Payload = RegionWire.Pending;
                cancellation = new CancellationTokenSource();
                var token = cancellation.Token;
                var target = exit;
                request = Task.Run(() =>
                {
                    try
                    {
                        var luid = Engine.AdapterLuid();
                        var result = RegionData.Fetch(target, luid, token);
                        return Engine.AdapterLuid() == luid ? result : RegionData.Failed;
                    }
                    catch { return RegionData.Failed; }
                }, token);
            }
            else if (request.IsCompleted)
            {
                data = request.Status == TaskStatus.RanToCompletion ? request.Result : RegionData.Failed;
                request = null;
                cancellation.Dispose();
                cancellation = null;
                publisher.Payload = data.PacketFor(Plan);
                age.Restart();
            }
        }

        /// <summary>
        /// Прекратить публикацию и отменить запрос.
        /// </summary>
        public void Dispose()
        {
            Reset();
            publisher?.Dispose();
            publisher = null;
        }
    }
}
