using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace RelativeProxy
{
    // Owned by the UI. No session credentials in this component. Fetch only
    // when a paired Chrome has connected and the worker reports a verified exit.
    internal sealed class ChromeRegion : IDisposable
    {
        static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string Host = Path.Combine(Root, "bridge", "host.json");
        static readonly string Relay = Path.Combine(Root, "bridge", RegionWire.RelayName);
        public static readonly string Extension = Path.Combine(Root, "extension");
        RegionPublisher publisher;
        ExitInfo exit;
        bool online, failed;
        RegionData data;
        Task<RegionData> request;
        CancellationTokenSource cancellation;
        readonly Stopwatch age = new Stopwatch();
        public TrafficPlan Plan = TrafficPlan.All;
        public bool Enabled
        {
            get
            {
                return publisher != null;
            }
        }
        public bool Connected
        {
            get
            {
                return publisher != null && publisher.Connected;
            }
        }
        public bool Ready
        {
            get
            {
                return Connected && data != null && data.Ready;
            }
        }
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
        static bool Registered()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RegionWire.RegistryKey))
                return string.Equals(key?.GetValue("") as string, Host, StringComparison.OrdinalIgnoreCase);
        }
        static void CheckFiles()
        {
            if (!File.Exists(Relay) || !File.Exists(Host) || !File.Exists(Path.Combine(Extension, "manifest.json")))
                throw new FileNotFoundException();
        }
        public ChromeRegion()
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
                catch { link.Dispose(); throw; }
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
        public void SetTunnel(bool active)
        {
            if (online == active)
                return;
            online = active;
            exit = null;
            Reset();
        }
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
        public void Tick()
        {
            if (!Enabled)
                return;
            if (online && !Plan.BrowserUsed)
            {
                if (request != null || data != null)
                    Reset();
                publisher.Payload = TrafficPlan.BrowserOff;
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
                publisher.Payload = data.Ready ? Plan.BrowserMessage(data.Packet) : data.Packet;
                age.Restart();
            }
        }
        public void Dispose()
        {
            Reset();
            publisher?.Dispose();
            publisher = null;
        }
    }
}
