// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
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
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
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
        /// Обработчик навигации без доступа к управлению соединением.
        /// </summary>
        readonly Func<string, CancellationToken, Task<bool>> inspect;

        /// <summary>
        /// Сопоставление доменов или открытие редактора по явному запросу из Chrome.
        /// </summary>
        readonly Func<DomainQuery, CancellationToken, Task<string>> domains;

        /// <summary>
        /// Источник состояний туннеля и получатель запроса региона.
        /// </summary>
        readonly ConnectionService connection;

        /// <summary>
        /// Настроить явные переходы по домену из всплывающей панели Chrome.
        /// </summary>
        /// <param name="connection">Служба текущего подключения.</param>
        /// <param name="inspect">Обработчик запроса в потоке интерфейса.</param>
        /// <param name="domains">Проверка доменов вкладки в Desktop.</param>
        public ChromeRegion(ConnectionService connection, Func<string, CancellationToken, Task<bool>> inspect,
            Func<DomainQuery, CancellationToken, Task<string>> domains = null)
        {
            this.connection = connection;
            this.inspect = inspect;
            this.domains = domains;
            connection.BrowserMessage += Accept;
            connection.StatusChanged += OnStatus;
            connection.Ended += OnEnd;
        }

        /// <summary>
        /// Обновить доступность моста и снять устаревшие назначения при потере связи.
        /// </summary>
        /// <param name="code">Состояние сетевой защиты.</param>
        /// <param name="title">Название этапа подключения.</param>
        /// <param name="detail">Пояснение к состоянию.</param>
        void OnStatus(string code, string title, string detail)
        {
            SetTunnel(connection.Active != null && !SessionStatus.IsTerminal(code) && code != "OFF");
            if (code is "HELD" or "UNSAFE" or "DEGRADED" || connection.Disconnecting)
                Reset();
            if (online)
                connection.RequestBrowser(Connected);
        }

        /// <summary>
        /// Не оставлять регион остановленного сеанса до следующего запуска.
        /// </summary>
        /// <param name="next">Запрошенное действие клиента.</param>
        void OnEnd(AfterDisconnect next) => SetTunnel(false);

        /// <summary>
        /// Состояние регионов браузера, полученное от сетевого процесса.
        /// </summary>
        string state;

        /// <summary>
        /// Признак подтверждённой работы туннеля.
        /// </summary>
        bool online;

        /// <summary>
        /// Признак ошибки инициализации связи с Chrome.
        /// </summary>
        bool failed;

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
                return Connected && online && state == "ready";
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
                if (state == "local")
                    return "Правила переданы в Chrome";
                if (state == "unavailable")
                    return "Регион выхода недоступен";
                return Ready ? "Регионы переданы в Chrome" : "Проверяем выходы…";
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
                if (state == "local")
                    return "Прямые сайты используют настройки браузера.";
                if (state == "unavailable")
                    return "При несовпадении IP или страны настройки браузера сохраняются.";
                return Ready ? "Обновите вкладку и проверьте маршрут сайта в расширении." :
                    "Подтверждаем каждый выход отдельно через выбранный сервер.";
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
        /// Удалить регистрацию этой установки, в том числе при недоступном модуле связи.
        /// </summary>
        internal static void Unregister()
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegionWire.RegistryKey, true);
            if (string.Equals(key?.GetValue("") as string, Host, StringComparison.OrdinalIgnoreCase))
                key.DeleteValue("", false);
        }

        /// <summary>
        /// Проверить наличие манифестов и исполняемого файла моста.
        /// </summary>
        internal static void CheckFiles()
        {
            if (!File.Exists(Relay) || !File.Exists(Host) || !File.Exists(Path.Combine(Extension, "manifest.json")) ||
                !File.Exists(Path.Combine(Extension, "worker.js")) || !File.Exists(Path.Combine(Extension, "routes.js")))
                throw new DisplayError("Мост Chrome или файлы расширения отсутствуют. Распакуйте клиент целиком.");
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
                    publisher = new RegionPublisher(Relay, inspect, domains);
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
                var link = new RegionPublisher(Relay, inspect, domains);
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
                Unregister();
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
            Reset();
        }

        /// <summary>
        /// Опубликовать только подготовленные сетевым процессом правила браузера.
        /// </summary>
        /// <param name="message">Краткое состояние и полный снимок без ключей профилей.</param>
        public void Accept(string message)
        {
            if (!online || !Connected)
                return;
            int separator = message.IndexOf('|');
            if (separator <= 0)
            {
                Reset();
                return;
            }
            state = message.Substring(0, separator);
            publisher.Payload = message.Substring(separator + 1);
        }

        /// <summary>
        /// Сбросить все координаты и сохранить признак занятого системного туннеля.
        /// </summary>
        public void Reset()
        {
            state = null;
            if (publisher != null)
                publisher.Payload = online ? RegionWire.Pending : RegionWire.Offline;
        }

        /// <summary>
        /// Не оставлять прежние регионы в очереди после отключения всех мостов.
        /// </summary>
        public void Tick()
        {
            connection.RequestBrowser(Connected);
            if (Enabled && !Connected)
                Reset();
        }

        /// <summary>
        /// Прекратить публикацию и отменить запрос.
        /// </summary>
        public void Dispose()
        {
            connection.BrowserMessage -= Accept;
            connection.StatusChanged -= OnStatus;
            connection.Ended -= OnEnd;
            Reset();
            publisher?.Dispose();
            publisher = null;
        }
    }
}
